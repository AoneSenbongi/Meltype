// SPDX-License-Identifier: GPL-3.0-or-later
#include <initguid.h>
#include "NativeComposition.h"
#include "NativeTsfCompatibility.h"
#include <sddl.h>
#include <algorithm>
#include <array>
#include <cstring>
#include <functional>
#include <vector>
#include <new>
#include <memory>
#include <inputscope.h>
#include <cstdio>
#include <shlobj.h>
#include <ctfutb.h>

DEFINE_GUID(CLSID_MeltypeNative, 0xf2d11628, 0x2679, 0x4dcc, 0x93,0x27,0x65,0x7e,0xf2,0xc1,0xa4,0x50);
DEFINE_GUID(GUID_MeltypeNativeProfile, 0x825c8537, 0x9fc0, 0x4951, 0xa1,0x97,0x1c,0x33,0xf7,0x7b,0x92,0x43);
namespace {
HINSTANCE module;
LONG liveObjects = 0;
// Input scope protections also used by lnkiai's Meltype IME (GPL-3.0-or-later).
// Keep password/PIN fields out of conversion; private fields disable learning.
// Copyright (C) 2026 lnkiai, GPL-3.0-or-later (mode icon rendering).
bool TaskbarIsDark() {
    DWORD value = 0, size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"SystemUsesLightTheme",
                     RRF_RT_REG_DWORD, nullptr, &value, &size) == ERROR_SUCCESS) {
        return value == 0;
    }
    return true;
}

// Adapted from lnkiai/Meltype LangBar.cpp (GPL-3.0-or-later).
HICON CreateModeIcon(const wchar_t* text) {
    int size = GetSystemMetrics(SM_CXSMICON);
    if (size <= 0) size = 16;
    BITMAPINFO info = {};
    info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth = size;
    info.bmiHeader.biHeight = -size;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HDC screen = GetDC(nullptr);
    HDC dc = CreateCompatibleDC(screen);
    HBITMAP color = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    ReleaseDC(nullptr, screen);
    if (color == nullptr) {
        DeleteDC(dc);
        return nullptr;
    }
    HGDIOBJ oldBitmap = SelectObject(dc, color);
    // 白で描いて、明るさをそのまま不透明度にする
    memset(bits, 0, static_cast<size_t>(size) * size * 4);
    HFONT font = CreateFontW(-MulDiv(size, 9, 16), 0, 0, 0, FW_BOLD, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                             ANTIALIASED_QUALITY, DEFAULT_PITCH, L"Yu Gothic UI");
    HGDIOBJ oldFont = SelectObject(dc, font);
    SetBkMode(dc, TRANSPARENT);
    SetTextCharacterExtra(dc, -std::max(1, size / 16));
    SetTextColor(dc, RGB(255, 255, 255));
    RECT rect = {0, 0, size, size};
    DrawTextW(dc, text, -1, &rect, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
    GdiFlush();
    BYTE ink = TaskbarIsDark() ? 255 : 0;
    auto* pixels = static_cast<BYTE*>(bits);
    for (int i = 0; i < size * size; i++) {
        BYTE alpha = pixels[i * 4 + 1];  // 緑の明るさ
        // 乗算済みアルファ
        BYTE value = static_cast<BYTE>(ink * alpha / 255);
        pixels[i * 4 + 0] = value;
        pixels[i * 4 + 1] = value;
        pixels[i * 4 + 2] = value;
        pixels[i * 4 + 3] = alpha;
    }
    SelectObject(dc, oldFont);
    DeleteObject(font);
    SelectObject(dc, oldBitmap);
    DeleteDC(dc);

    HBITMAP mask = CreateBitmap(size, size, 1, 1, nullptr);
    ICONINFO iconInfo = {};
    iconInfo.fIcon = TRUE;
    iconInfo.hbmColor = color;
    iconInfo.hbmMask = mask;
    HICON icon = CreateIconIndirect(&iconInfo);
    DeleteObject(color);
    DeleteObject(mask);
    return icon;
}


bool ProtectedInputScope(InputScope scope) {
  switch (scope) {
    case IS_PASSWORD: case IS_NUMERIC_PASSWORD: case IS_NUMERIC_PIN:
    case IS_ALPHANUMERIC_PIN: case IS_ALPHANUMERIC_PIN_SET: return true;
    default: return false;
  }
}
template<class T> struct Ptr {
  T* p = nullptr;
  ~Ptr() { if (p) p->Release(); }
  T* operator->() const { return p; }
};
std::wstring PipeName() {
  HANDLE token = nullptr;
  if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return {};
  DWORD bytes = 0;
  GetTokenInformation(token, TokenUser, nullptr, 0, &bytes);
  std::vector<BYTE> data(bytes);
  bool ok = GetTokenInformation(token, TokenUser, data.data(), bytes, &bytes);
  CloseHandle(token);
  if (!ok) return {};
  LPWSTR sid = nullptr;
  if (!ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(data.data())->User.Sid, &sid)) return {};
  std::wstring name = L"\\\\.\\pipe\\Meltype.NativeComposition." + std::wstring(sid);
  LocalFree(sid);
  return name;
}

// Based on the local pipe peer checks in lnkiai/Meltype native/tip/Pipe.cpp.
// Copyright (C) 2026 lnkiai, GPL-3.0-or-later.
bool TrustedServer(HANDLE pipe) {
  ULONG serverId = 0;
  if (!GetNamedPipeServerProcessId(pipe, &serverId)) return false;
  HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, serverId);
  if (!process) return false;
  HANDLE server = nullptr, self = nullptr;
  bool trusted = false;
  if (OpenProcessToken(process, TOKEN_QUERY, &server) && OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &self)) {
    auto tokenInfo = [](HANDLE token, TOKEN_INFORMATION_CLASS kind) {
      DWORD size = 0; GetTokenInformation(token, kind, nullptr, 0, &size);
      std::vector<BYTE> info(size);
      if (!size || !GetTokenInformation(token, kind, info.data(), size, &size)) info.clear();
      return info;
    };
    auto serverUser = tokenInfo(server, TokenUser), ownUser = tokenInfo(self, TokenUser);
    auto integrity = tokenInfo(server, TokenIntegrityLevel);
    if (!serverUser.empty() && !ownUser.empty() && !integrity.empty()) {
      auto sid = reinterpret_cast<TOKEN_MANDATORY_LABEL*>(integrity.data())->Label.Sid;
      trusted = EqualSid(reinterpret_cast<TOKEN_USER*>(serverUser.data())->User.Sid,
                         reinterpret_cast<TOKEN_USER*>(ownUser.data())->User.Sid) &&
          *GetSidSubAuthority(sid, *GetSidSubAuthorityCount(sid) - 1) >= SECURITY_MANDATORY_MEDIUM_RID;
    }
  }
  if (self) CloseHandle(self);
  if (server) CloseHandle(server);
  CloseHandle(process);
  return trusted;
}
bool Transfer(HANDLE pipe, void* data, DWORD size, bool write) {
  auto* next = static_cast<BYTE*>(data);
  while (size) {
    OVERLAPPED operation{};
    operation.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!operation.hEvent) return false;
    DWORD count = 0;
    BOOL done = write ? WriteFile(pipe, next, size, &count, &operation) : ReadFile(pipe, next, size, &count, &operation);
    if (!done && GetLastError() == ERROR_IO_PENDING) {
      if (WaitForSingleObject(operation.hEvent, 3000) == WAIT_OBJECT_0) done = GetOverlappedResult(pipe, &operation, &count, FALSE);
      else { CancelIoEx(pipe, &operation); GetOverlappedResult(pipe, &operation, &count, TRUE); }
    }
    CloseHandle(operation.hEvent);
    if (!done || !count || count > size) return false;
    size -= count; next += count;
  }
  return true;
}
struct Action { int kind; std::wstring text; };
struct Reply {
  bool replay = false, converting = false;
  bool switchToJapanese = false, directDetection = false, evaluationPending = false;
  int selected = -1;
  std::vector<Action> actions;
  std::vector<std::wstring> candidates;
  std::wstring typed;
};
class Channel {
 public:
  Channel() = default;
  explicit Channel(std::wstring testPipe) : testPipe_(std::move(testPipe)) {}
  HANDLE pipe = INVALID_HANDLE_VALUE;
  ~Channel() { Close(); }
  void Close() { if (pipe != INVALID_HANDLE_VALUE) { CloseHandle(pipe); pipe = INVALID_HANDLE_VALUE; } }
  void SetTestPipe(std::wstring name) { Close(); testPipe_ = std::move(name); }
  bool Connect() {
    if (pipe != INVALID_HANDLE_VALUE) return true;
    auto name = testPipe_.empty() ? PipeName() : testPipe_;
    if (name.empty() || !WaitNamedPipeW(name.c_str(), 30)) return false;
    pipe = CreateFileW(name.c_str(), (FILE_GENERIC_READ | FILE_GENERIC_WRITE) & ~FILE_CREATE_PIPE_INSTANCE, 0, nullptr, OPEN_EXISTING,
                       FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, nullptr);
    if (pipe == INVALID_HANDLE_VALUE) return false;
    if (!TrustedServer(pipe)) { Close(); return false; }
    return true;
  }
  bool Call(int operation, int vk, int scan, WCHAR character, int flags, Reply& reply, const std::wstring& extra = {}) {
    if (!Connect()) return false;
    std::array<BYTE, 32> request{};
    int fields[]{1, operation, vk, scan, static_cast<int>(character), flags | 32};
    if (operation >= 2) { if (extra.size() > 4096) return false; fields[4] = static_cast<int>(extra.size()); }
    std::memcpy(request.data(), fields, sizeof(fields));
    auto time = GetTickCount64();
    std::memcpy(request.data() + 24, &time, sizeof(time));
    int size = 0;
    if (!Transfer(pipe, request.data(), static_cast<DWORD>(request.size()), true) ||
        (operation >= 2 && !extra.empty() && !Transfer(pipe, const_cast<WCHAR*>(extra.data()), static_cast<DWORD>(extra.size() * 2), true)) ||
        !Transfer(pipe, &size, sizeof(size), false) || size < 20 || size > 1048576) { Close(); return false; }
    std::vector<BYTE> bytes(size);
    if (!Transfer(pipe, bytes.data(), size, false)) { Close(); return false; }
    size_t offset = 0;
    auto integer = [&](int& value) {
      if (offset + 4 > bytes.size()) return false;
      std::memcpy(&value, bytes.data() + offset, 4); offset += 4; return true;
    };
    auto text = [&](std::wstring& value) {
      int length = 0;
      if (!integer(length) || length < 0 || length > 131072 || length % 2 || offset + length > bytes.size()) return false;
      value.resize(length / 2);
      if (length) std::memcpy(value.data(), bytes.data() + offset, length);
      offset += length; return true;
    };
    int replay = 0, count = 0, converting = 0;
    if (!integer(replay) || !integer(count) || count < 0 || count > 256) { Close(); return false; }
    for (int i = 0; i < count; ++i) {
      Action action;
      if (!integer(action.kind) || !text(action.text) || action.kind < 0 || action.kind > 4) { Close(); return false; }
      reply.actions.push_back(std::move(action));
    }
    if (!integer(converting) || !integer(reply.selected) || !integer(count) || count < 0 || count > 256) { Close(); return false; }
    for (int i = 0; i < count; ++i) { std::wstring value; if (!text(value)) { Close(); return false; } reply.candidates.push_back(std::move(value)); }
    // Old brokers omit the optional header. New brokers send it only on request.
    if (offset < bytes.size() && !text(reply.typed)) { Close(); return false; }
    if (offset != bytes.size()) { Close(); return false; }
    reply.replay = (replay & 1) != 0; reply.switchToJapanese = (replay & 2) != 0;
    reply.directDetection = (replay & 4) != 0; reply.converting = converting != 0;
    reply.evaluationPending = (replay & 8) != 0;
    return true;
  }
 private:
  std::wstring testPipe_;
};
class Edit final : public ITfEditSession {
 public:
  explicit Edit(std::function<HRESULT(TfEditCookie)> run) : run_(std::move(run)) { InterlockedIncrement(&liveObjects); }
  ~Edit() { InterlockedDecrement(&liveObjects); }
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** value) override {
    if (!value) return E_POINTER;
    *value = nullptr;
    if (iid != IID_IUnknown && iid != IID_ITfEditSession) return E_NOINTERFACE;
    *value = static_cast<ITfEditSession*>(this); AddRef(); return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override { return ++refs_; }
  ULONG STDMETHODCALLTYPE Release() override { ULONG n = --refs_; if (!n) delete this; return n; }
  HRESULT STDMETHODCALLTYPE DoEditSession(TfEditCookie cookie) override { try { return run_(cookie); } catch (...) { return E_FAIL; } }
 private:
  ULONG refs_ = 1;
  std::function<HRESULT(TfEditCookie)> run_;
};

class TextService final : public MeltypeTextInputProcessorEx, public ITfKeyEventSink, public ITfThreadMgrEventSink, public ITfLangBarItemButton, public ITfSource, public ITfCompartmentEventSink, public ITfTextEditSink {
 public:
  void SetTestPipe(const WCHAR* name) { if (testing_ && name) channel_.SetTestPipe(name); }
  explicit TextService(bool testing = false) : testing_(testing) { InterlockedIncrement(&liveObjects); }
  ~TextService() { Deactivate(); composition_->Release(); InterlockedDecrement(&liveObjects); }
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** value) override {
    if (!value) return E_POINTER;
    *value = nullptr;
    if (iid == IID_IUnknown || iid == IID_ITfTextInputProcessor || iid == IID_MeltypeTextInputProcessorEx) *value = static_cast<MeltypeTextInputProcessorEx*>(this);
    else if (iid == IID_ITfKeyEventSink) *value = static_cast<ITfKeyEventSink*>(this);
    else if (iid == IID_ITfThreadMgrEventSink) *value = static_cast<ITfThreadMgrEventSink*>(this);
    else if (iid == IID_ITfLangBarItem || iid == IID_ITfLangBarItemButton) *value = static_cast<ITfLangBarItemButton*>(this);
    else if (iid == IID_ITfSource) *value = static_cast<ITfSource*>(this);
    else if (iid == IID_ITfCompartmentEventSink) *value = static_cast<ITfCompartmentEventSink*>(this);
    else if (iid == IID_ITfTextEditSink) *value = static_cast<ITfTextEditSink*>(this);
    else return E_NOINTERFACE;
    AddRef(); return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override { return ++refs_; }
  ULONG STDMETHODCALLTYPE Release() override { ULONG n = --refs_; if (!n) delete this; return n; }
  HRESULT STDMETHODCALLTYPE ActivateEx(ITfThreadMgr* thread, TfClientId client, DWORD flags) override {
    (void)flags;
    return Activate(thread, client);
  }
  HRESULT STDMETHODCALLTYPE Activate(ITfThreadMgr* thread, TfClientId client) override {
    if (!thread || thread_) return E_INVALIDARG;
    Ptr<ITfKeystrokeMgr> keys;
    HRESULT hr = thread->QueryInterface(IID_ITfKeystrokeMgr, reinterpret_cast<void**>(&keys.p));
    if (FAILED(hr)) return hr;
    // The isolated test thread owns an application client ID, not a registered TIP ID.
    // Tests invoke the same key sink directly without registering a system IME.
    hr = testing_ ? S_OK : keys->AdviseKeyEventSink(client, this, TRUE);
    if (FAILED(hr)) return hr;
    thread_ = thread; thread_->AddRef(); client_ = client;
    if (!testing_) {
      TF_PRESERVEDKEY toggle{VK_KANJI, TF_MOD_IGNORE_ALL_MODIFIER};
      hr = keys->PreserveKey(client_, MeltypeToggleKey, &toggle, L"Meltype 自動／英語", 13);
      if (FAILED(hr)) { Deactivate(); return hr; }
      toggleRegistered_ = true;
    }
    Ptr<ITfSource> source;
    hr = thread_->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&source.p));
    if (SUCCEEDED(hr)) hr = source->AdviseSink(IID_ITfThreadMgrEventSink, static_cast<ITfThreadMgrEventSink*>(this), &focusCookie_);
    if (FAILED(hr)) { Deactivate(); return hr; }
    Ptr<ITfCompartmentMgr> compartments;
    hr = thread_->QueryInterface(IID_ITfCompartmentMgr, reinterpret_cast<void**>(&compartments.p));
    if (SUCCEEDED(hr)) hr = compartments->GetCompartment(GUID_COMPARTMENT_KEYBOARD_OPENCLOSE, &openClose_.p);
    VARIANT open; VariantInit(&open);
    if (SUCCEEDED(hr)) hr = openClose_->GetValue(&open);
    if (SUCCEEDED(hr)) {
      if (open.vt == VT_I4) japanese_ = open.lVal != 0;
      else hr = WriteInputMode(japanese_);
    }
    VariantClear(&open);
    Ptr<ITfSource> openSource;
    if (SUCCEEDED(hr)) hr = openClose_->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&openSource.p));
    if (SUCCEEDED(hr)) hr = openSource->AdviseSink(IID_ITfCompartmentEventSink, static_cast<ITfCompartmentEventSink*>(this), &openCookie_);
    if (FAILED(hr)) { Deactivate(); return hr; }
    if (!testing_) {
      Ptr<ITfLangBarItemMgr> bar;
      hr = thread_->QueryInterface(IID_ITfLangBarItemMgr, reinterpret_cast<void**>(&bar.p));
      if (SUCCEEDED(hr)) hr = bar->AddItem(static_cast<ITfLangBarItemButton*>(this));
      if (FAILED(hr)) { Deactivate(); return hr; }
      modeRegistered_ = true;
    }
    RefreshInputContext();
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE Deactivate() override {
    StopEvaluationTimer();
    CancelBracketCaret();
    if (evaluationWindow_) { DestroyWindow(evaluationWindow_); evaluationWindow_ = nullptr; }
    if (!thread_) return S_OK;
    FinishCurrent();
    ClearInputContext();
    if (openClose_.p) {
      Ptr<ITfSource> openSource;
      if (openCookie_ != TF_INVALID_COOKIE && SUCCEEDED(openClose_->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&openSource.p)))) openSource->UnadviseSink(openCookie_);
      openCookie_ = TF_INVALID_COOKIE;
      openClose_->Release(); openClose_.p = nullptr;
    }
    if (modeRegistered_) {
      Ptr<ITfLangBarItemMgr> bar;
      if (SUCCEEDED(thread_->QueryInterface(IID_ITfLangBarItemMgr, reinterpret_cast<void**>(&bar.p)))) bar->RemoveItem(static_cast<ITfLangBarItemButton*>(this));
      modeRegistered_ = false;
    }
    if (modeSink_) { modeSink_->Release(); modeSink_ = nullptr; }
    Ptr<ITfSource> source;
    if (SUCCEEDED(thread_->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&source.p))) && focusCookie_ != TF_INVALID_COOKIE) source->UnadviseSink(focusCookie_);
    focusCookie_ = TF_INVALID_COOKIE;
    Ptr<ITfKeystrokeMgr> keys;
    if (!testing_ && SUCCEEDED(thread_->QueryInterface(IID_ITfKeystrokeMgr, reinterpret_cast<void**>(&keys.p)))) {
      if (toggleRegistered_) {
        TF_PRESERVEDKEY toggle{VK_KANJI, TF_MOD_IGNORE_ALL_MODIFIER};
        keys->UnpreserveKey(MeltypeToggleKey, &toggle); toggleRegistered_ = false;
      }
      keys->UnadviseKeyEventSink(client_);
    }
    auto* old = thread_; thread_ = nullptr; old->Release();
    channel_.Close();
    if (popup_) { DestroyWindow(popup_); popup_ = nullptr; }
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnSetFocus(BOOL foreground) override { if (!foreground) FinishCurrent(); return S_OK; }
  HRESULT STDMETHODCALLTYPE OnInitDocumentMgr(ITfDocumentMgr*) override { return S_OK; }
  HRESULT STDMETHODCALLTYPE OnUninitDocumentMgr(ITfDocumentMgr*) override { return S_OK; }
  HRESULT STDMETHODCALLTYPE OnSetFocus(ITfDocumentMgr* now, ITfDocumentMgr* before) override { if (now != before) FinishCurrent(); RefreshInputContext(now, true); return S_OK; }
  HRESULT STDMETHODCALLTYPE OnPushContext(ITfContext*) override { RefreshInputContext(); return S_OK; }
  HRESULT STDMETHODCALLTYPE OnPopContext(ITfContext* context) override { if (context == composition_->Context()) FinishCurrent(); RefreshInputContext(); return S_OK; }
  HRESULT STDMETHODCALLTYPE OnPreservedKey(ITfContext* context, REFGUID guid, BOOL* eaten) override {
    if (!eaten) return E_POINTER;
    *eaten = guid == MeltypeToggleKey && Eligible(context, VK_KANJI);
    if (*eaten) SetInputMode(!japanese_);
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyDown(ITfContext* context, WPARAM vk, LPARAM, BOOL* eaten) override {
    *eaten = Eligible(context, vk) && (Toggle(vk) || channel_.Connect()); return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyUp(ITfContext*, WPARAM vk, LPARAM, BOOL* eaten) override { *eaten = !ReplayedByMeltype() && vk < 256 && captured_[vk]; return S_OK; }
  HRESULT STDMETHODCALLTYPE OnKeyDown(ITfContext* context, WPARAM vk, LPARAM lparam, BOOL* eaten) override { return Key(context, vk, lparam, false, eaten); }
  HRESULT STDMETHODCALLTYPE OnKeyUp(ITfContext* context, WPARAM vk, LPARAM lparam, BOOL* eaten) override { return Key(context, vk, lparam, true, eaten); }
  HRESULT STDMETHODCALLTYPE GetInfo(TF_LANGBARITEMINFO* info) override {
    if (!info) return E_POINTER;
    *info = {}; info->clsidService = CLSID_MeltypeNative; info->guidItem = GUID_LBI_INPUTMODE;
    info->dwStyle = TF_LBI_STYLE_BTN_BUTTON | TF_LBI_STYLE_SHOWNINTRAY;
    lstrcpyW(info->szDescription, L"Meltypeの入力モード"); return S_OK;
  }
  HRESULT STDMETHODCALLTYPE GetStatus(DWORD* status) override { if (!status) return E_POINTER; *status = 0; return S_OK; }
  HRESULT STDMETHODCALLTYPE Show(BOOL) override { return E_NOTIMPL; }
  HRESULT STDMETHODCALLTYPE GetTooltipString(BSTR* text) override {
    if (!text) return E_POINTER;
    *text = SysAllocString(!InputContextAvailable() ? L"Meltype: 英語（この入力欄ではIMEを使用できません）" :
        japanese_ ? L"Meltype: 自動（クリックで英語）" : L"Meltype: 英語（クリックで自動）");
    return *text ? S_OK : E_OUTOFMEMORY;
  }
  HRESULT STDMETHODCALLTYPE GetText(BSTR* text) override {
    if (!text) return E_POINTER;
    *text = SysAllocString(AutomaticForDisplay() ? L"自動" : L"英語"); return *text ? S_OK : E_OUTOFMEMORY;
  }
  HRESULT STDMETHODCALLTYPE GetIcon(HICON* icon) override {
    if (!icon) return E_POINTER;
    *icon = CreateModeIcon(AutomaticForDisplay() ? L"自動" : L"英語");
    return *icon ? S_OK : E_FAIL;
  }
  HRESULT STDMETHODCALLTYPE OnClick(TfLBIClick click, POINT, const RECT*) override {
    if (click == TF_LBI_CLK_LEFT && InputContextAvailable()) SetInputMode(!japanese_); return S_OK;
  }
  HRESULT STDMETHODCALLTYPE InitMenu(ITfMenu*) override { return S_OK; }
  HRESULT STDMETHODCALLTYPE OnMenuSelect(UINT) override { return S_OK; }
  HRESULT STDMETHODCALLTYPE AdviseSink(REFIID iid, IUnknown* sink, DWORD* cookie) override {
    if (iid != IID_ITfLangBarItemSink) return CONNECT_E_CANNOTCONNECT;
    if (!sink || !cookie) return E_POINTER;
    if (modeSink_) return CONNECT_E_ADVISELIMIT;
    HRESULT hr = sink->QueryInterface(iid, reinterpret_cast<void**>(&modeSink_));
    if (SUCCEEDED(hr)) *cookie = 1; return hr;
  }
  HRESULT STDMETHODCALLTYPE UnadviseSink(DWORD cookie) override {
    if (cookie != 1 || !modeSink_) return CONNECT_E_NOCONNECTION;
    modeSink_->Release(); modeSink_ = nullptr; return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnChange(REFGUID guid) override {
    if (guid == GUID_COMPARTMENT_KEYBOARD_DISABLED || guid == GUID_COMPARTMENT_EMPTYCONTEXT) {
      NotifyInputMode(); return S_OK;
    }
    if (guid != GUID_COMPARTMENT_KEYBOARD_OPENCLOSE || !openClose_.p) return S_OK;
    VARIANT value; VariantInit(&value);
    if (SUCCEEDED(openClose_->GetValue(&value)) && value.vt == VT_I4) ApplyInputMode(value.lVal != 0);
    VariantClear(&value); return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnEndEdit(ITfContext* context, TfEditCookie cookie, ITfEditRecord*) override {
    if (context == inputContext_.p) {
      const bool before = inputAvailable_;
      inputAvailable_ = ContextAllowsInput(context, false, cookie);
      if (before != inputAvailable_) NotifyInputMode();
    }
    return S_OK;
  }
  bool CandidateRefreshForTest() {
    if (!testing_) return false;
    visible_.converting = true;
    visible_.candidates = {L"橋", L"箸", L"端"};
    visible_.selected = 0;
    RECT anchor{-32000, -32000, -31998, -31976};
    ShowPopup(anchor);
    if (!popup_) return false;
    UpdateWindow(popup_);
    ValidateRect(popup_, nullptr);
    visible_.selected = 1;
    ShowPopup(anchor);
    bool refresh = GetUpdateRect(popup_, nullptr, FALSE) != FALSE;
    UpdateWindow(popup_);
    // Exercise the same result handler used after an application's GetTextExt.
    visible_.typed.clear();
    visible_.candidates.assign(1, L"candidate"); visible_.selected = 0;
    POINT point{}; MONITORINFO monitor{}; monitor.cbSize = sizeof(monitor);
    if (!GetMonitorInfoW(MonitorFromPoint(point, MONITOR_DEFAULTTOPRIMARY), &monitor)) return false;
    RECT bottom{monitor.rcWork.left + 40, monitor.rcWork.bottom - 100,
                monitor.rcWork.left + 42, monitor.rcWork.bottom - 76};
    PopupLayoutResult(S_OK, bottom);
    visible_.candidates.assign(9, L"candidate"); visible_.selected = 8;
    PopupLayoutResult(TS_E_NOLAYOUT, {});
    RECT client{}, bounds{};
    GetClientRect(popup_, &client); GetWindowRect(popup_, &bounds);
    bool sized = client.bottom >= 4 + 9 * 24 && bounds.bottom <= bottom.top;
    std::printf("candidate layout failure: client=%ld required=%d above=%s\n",
                client.bottom, 4 + 9 * 24, bounds.bottom <= bottom.top ? "yes" : "no");
    HWND foreground = GetForegroundWindow();
    visible_.typed = L"typed";
    PopupLayoutResult(TS_E_NOLAYOUT, {});
    GetClientRect(popup_, &client);
    sized = sized && client.bottom >= 4 + 10 * 24;
    visible_.typed.clear(); visible_.candidates.assign(1, L"candidate"); visible_.selected = 0;
    PopupLayoutResult(E_FAIL, {});
    GetClientRect(popup_, &client); GetWindowRect(popup_, &bounds);
    sized = sized && client.bottom < 60 && bounds.top >= bottom.bottom;
    RECT recovered{monitor.rcWork.left + 40, monitor.rcWork.top + 20,
                   monitor.rcWork.left + 42, monitor.rcWork.top + 44};
    PopupLayoutResult(S_OK, recovered);
    GetWindowRect(popup_, &bounds);
    sized = sized && bounds.top == recovered.bottom + 2;
    visible_.candidates.assign(9, L"candidate");
    PopupLayoutResult(S_OK, {});
    GetClientRect(popup_, &client);
    sized = sized && client.bottom >= 4 + 9 * 24;
    HidePopup();
    PopupLayoutResult(TS_E_NOLAYOUT, {});
    sized = sized && !IsWindowVisible(popup_) && !popupAnchorValid_;
    PopupLayoutResult(S_OK, {});
    sized = sized && !IsWindowVisible(popup_);
    PopupLayoutResult(S_OK, recovered);
    sized = sized && IsWindowVisible(popup_) && GetForegroundWindow() == foreground;
    HidePopup();
    DestroyWindow(popup_); popup_ = nullptr;
    return refresh && sized;
  }

  bool CandidatePlacementForTest() {
    if (!testing_) return false;
    POINT point{};
    MONITORINFO monitor{}; monitor.cbSize = sizeof(monitor);
    if (!GetMonitorInfoW(MonitorFromPoint(point, MONITOR_DEFAULTTOPRIMARY), &monitor)) return false;
    const RECT work = monitor.rcWork;
    HWND foreground = GetForegroundWindow();
    visible_.converting = true;
    auto show = [&](RECT anchor, int rows, bool above) {
      visible_.candidates.assign(rows, L"候補"); visible_.selected = 0;
      ShowPopup(anchor);
      RECT actual{};
      if (!popup_ || !GetWindowRect(popup_, &actual)) return false;
      return actual.left >= work.left && actual.right <= work.right &&
          actual.top >= work.top && actual.bottom <= work.bottom &&
          (above ? actual.bottom <= anchor.top : actual.top >= anchor.bottom) &&
          GetForegroundWindow() == foreground;
    };
    RECT bottom{work.left + 40, work.bottom - 26, work.left + 42, work.bottom - 2};
    RECT top{work.left + 40, work.top + 10, work.left + 42, work.top + 34};
    RECT right{work.right - 4, work.top + 10, work.right - 2, work.top + 34};
    RECT resizing{work.left + 40, work.bottom - 110, work.left + 42, work.bottom - 86};
    bool result = show(bottom, 9, true) && show(top, 9, false) && show(right, 9, false) &&
        show(resizing, 1, false) && show(resizing, 9, true);
    visible_.typed = L"kyouhaiitenki";
    result = result && show(bottom, 9, true) && show(top, 9, false) && show(right, 9, false) && show(top, 0, false);
    RECT headerOnly{};
    result = result && GetClientRect(popup_, &headerOnly) && headerOnly.bottom >= 24;
    if (popup_) { DestroyWindow(popup_); popup_ = nullptr; }
    return result;
  }

 private:
  ULONG refs_ = 1;
  ITfThreadMgr* thread_ = nullptr;
  TfClientId client_ = 0;
  DWORD focusCookie_ = TF_INVALID_COOKIE;
  Ptr<ITfCompartment> openClose_;
  LONG directCaret_ = -1;
  LONG directReadPosition_ = -1;
  DWORD openCookie_ = TF_INVALID_COOKIE;
  meltype::NativeComposition* composition_ = new meltype::NativeComposition;
  Channel channel_;
  std::array<bool, 256> captured_{};
  std::wstring preedit_;
  Reply visible_;
  HWND popup_ = nullptr;
  RECT popupAnchor_{};
  bool popupAnchorValid_ = false;
  bool testing_ = false;
  bool japanese_ = true;
  bool snippetBoundary_ = false;
  bool privateField_ = false;
  bool toggleRegistered_ = false;
  bool modeRegistered_ = false;
  ITfLangBarItemSink* modeSink_ = nullptr;
  Ptr<ITfContext> inputContext_;
  DWORD inputEditCookie_ = TF_INVALID_COOKIE;
  bool inputAvailable_ = true;
  std::array<Ptr<ITfCompartment>, 2> inputRestrictions_;
  std::array<DWORD, 2> inputCookies_{TF_INVALID_COOKIE, TF_INVALID_COOKIE};
  struct FinishState { bool pending = false; };
  std::shared_ptr<FinishState> finishing_ = std::make_shared<FinishState>();

  // Read the selection under the caller's TSF edit lock.
  static bool ReadSelection(ITfContext* context, TfEditCookie cookie, Ptr<ITfRange>& range) {
    TF_SELECTION selection{};
    ULONG fetched = 0;
    HRESULT hr = context->GetSelection(cookie, TF_DEFAULT_SELECTION, 1, &selection, &fetched);
    range.p = selection.range;
    return SUCCEEDED(hr) && fetched == 1 && range.p;
  }
  bool HasFocus(ITfContext* context) const {
    Ptr<ITfDocumentMgr> focused;
    Ptr<ITfContext> current;
    return SUCCEEDED(thread_->GetFocus(&focused.p)) && focused.p &&
        SUCCEEDED(focused->GetTop(&current.p)) && current.p == context;
  }


  // Key state from the current message and the physical keyboard.
  // KeyboardMonitor.InjectedMarker: MK already handled these replayed keys.
  static constexpr LPARAM replayMarker = 0x4D454C54;
  static bool ReplayedByMeltype() { return GetMessageExtraInfo() == replayMarker; }
  bool ShortcutModifierDown() const {
    return !testing_ && (GetKeyState(VK_CONTROL) < 0 || GetKeyState(VK_MENU) < 0 ||
        GetKeyState(VK_LWIN) < 0 || GetKeyState(VK_RWIN) < 0);
  }
  bool PlainEnter(WPARAM vk) const {
    return vk == VK_RETURN && (testing_ || (!ShortcutModifierDown() && GetKeyState(VK_SHIFT) >= 0));
  }
  static bool PhysicalModifierDown() {
    for (int vk : {VK_CONTROL, VK_SHIFT, VK_MENU, VK_LWIN, VK_RWIN})
      if (GetAsyncKeyState(vk) < 0) return true;
    return false;
  }

  // Input mode and the Windows open/close compartment.
  HRESULT WriteInputMode(bool automatic) {
    VARIANT value;
    VariantInit(&value);
    value.vt = VT_I4;
    value.lVal = automatic ? 1 : 0;
    return openClose_->SetValue(client_, &value);
  }
  void NotifyInputMode() {
    if (modeSink_) modeSink_->OnUpdate(TF_LBI_ICON | TF_LBI_TEXT | TF_LBI_TOOLTIP);
  }
  void SetInputMode(bool automatic) {
    ApplyInputMode(automatic);
    if (openClose_.p) WriteInputMode(automatic);
  }
  void ApplyInputMode(bool automatic) {
    if (japanese_ == automatic) return;
    FinishCurrent(); japanese_ = automatic;
    NotifyInputMode();
  }
  void SetInputModeAfterDetection() {
    // Keep the connection and the composition just created by the broker.
    japanese_ = true;
    if (openClose_.p) WriteInputMode(true);
    NotifyInputMode();
  }
  bool AutomaticForDisplay() { return japanese_ && InputContextAvailable(); }
  static bool Toggle(WPARAM vk) { return vk == VK_KANJI || vk == VK_IME_ON || vk == VK_IME_OFF || vk == 0xf3 || vk == 0xf4; }

  // Input context, field restrictions and snippet boundaries.
  void ClearInputContext() {
    for (size_t i = 0; i < inputRestrictions_.size(); ++i) {
      if (!inputRestrictions_[i].p) continue;
      Ptr<ITfSource> source;
      if (inputCookies_[i] != TF_INVALID_COOKIE && SUCCEEDED(inputRestrictions_[i]->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&source.p))))
        source->UnadviseSink(inputCookies_[i]);
      inputCookies_[i] = TF_INVALID_COOKIE;
      inputRestrictions_[i]->Release(); inputRestrictions_[i].p = nullptr;
    }
    if (inputContext_.p) {
      Ptr<ITfSource> source;
      if (inputEditCookie_ != TF_INVALID_COOKIE && SUCCEEDED(inputContext_->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&source.p))))
        source->UnadviseSink(inputEditCookie_);
      inputEditCookie_ = TF_INVALID_COOKIE;
      inputContext_->Release(); inputContext_.p = nullptr;
    }
  }
  void RefreshInputContext(ITfDocumentMgr* focused = nullptr, bool focusEvent = false) {
    ClearInputContext();
    Ptr<ITfDocumentMgr> document;
    if (focusEvent) { document.p = focused; if (document.p) document->AddRef(); }
    else if (thread_) thread_->GetFocus(&document.p);
    if (document.p)
      document->GetTop(&inputContext_.p);
    if (inputContext_.p) {
      Ptr<ITfSource> source;
      if (SUCCEEDED(inputContext_->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&source.p))))
        source->AdviseSink(IID_ITfTextEditSink, static_cast<ITfTextEditSink*>(this), &inputEditCookie_);
      Ptr<ITfCompartmentMgr> manager;
      if (SUCCEEDED(inputContext_->QueryInterface(IID_ITfCompartmentMgr, reinterpret_cast<void**>(&manager.p)))) {
        const GUID* ids[]{&GUID_COMPARTMENT_KEYBOARD_DISABLED, &GUID_COMPARTMENT_EMPTYCONTEXT};
        for (size_t i = 0; i < inputRestrictions_.size(); ++i) {
          Ptr<ITfSource> source;
          if (SUCCEEDED(manager->GetCompartment(*ids[i], &inputRestrictions_[i].p)) &&
              SUCCEEDED(inputRestrictions_[i]->QueryInterface(IID_ITfSource, reinterpret_cast<void**>(&source.p))))
            source->AdviseSink(IID_ITfCompartmentEventSink, static_cast<ITfCompartmentEventSink*>(this), &inputCookies_[i]);
        }
      }
    }
    NotifyInputMode();
  }
  bool InputContextAvailable() {
    // With no editor Windows owns the disabled indicator; preserve the selected mode.
    if (!inputContext_.p) return true;
    inputAvailable_ = ContextAllowsInput(inputContext_.p, false);
    return inputAvailable_;
  }
  bool ContextAllowsInput(ITfContext* context, bool inspectBoundary, TfEditCookie readCookie = TF_INVALID_COOKIE) {
    TF_STATUS status{};
    if (FAILED(context->GetStatus(&status)) || (status.dwDynamicFlags & TF_SD_READONLY)) return false;
    Ptr<ITfCompartmentMgr> manager;
    if (SUCCEEDED(context->QueryInterface(IID_ITfCompartmentMgr, reinterpret_cast<void**>(&manager.p)))) {
      for (const GUID* id : {&GUID_COMPARTMENT_KEYBOARD_DISABLED, &GUID_COMPARTMENT_EMPTYCONTEXT}) {
        Ptr<ITfCompartment> compartment;
        VARIANT value; VariantInit(&value);
        if (SUCCEEDED(manager->GetCompartment(*id, &compartment.p)) && SUCCEEDED(compartment->GetValue(&value))) {
          bool disabled = value.vt == VT_I4 && value.lVal != 0;
          VariantClear(&value);
          if (disabled) return false;
        }
      }
    }
    bool protectedInput = false, privateInput = false;
    if (inspectBoundary) snippetBoundary_ = false;
    auto* scopeEdit = new Edit([&](TfEditCookie cookie) {
      Ptr<ITfRange> range;
      if (!ReadSelection(context, cookie, range)) return E_FAIL;
      if (inspectBoundary && bracketStart_.p && !composition_->Active() && !AtBracket(cookie, context, range.p)) {
        CancelBracketCaret();
        ForgetBracket();
      }
      Ptr<ITfRange> before;
      if (inspectBoundary && SUCCEEDED(range->Clone(&before.p)) && SUCCEEDED(before->Collapse(cookie, TF_ANCHOR_START))) {
        LONG shifted = 0;
        if (SUCCEEDED(before->ShiftStart(cookie, -1, &shifted, nullptr))) {
          WCHAR character = 0; ULONG read = 0;
          if (SUCCEEDED(before->GetText(cookie, 0, &character, 1, &read)))
            snippetBoundary_ = read == 0 || iswspace(character);
        }
      }
      auto inspectScope = [&](ITfReadOnlyProperty* property) {
        VARIANT value; VariantInit(&value);
        HRESULT result = property->GetValue(cookie, range.p, &value);
        if (SUCCEEDED(result) && value.vt == VT_UNKNOWN && value.punkVal) {
          Ptr<ITfInputScope> scope;
          if (FAILED(value.punkVal->QueryInterface(IID_ITfInputScope, reinterpret_cast<void**>(&scope.p)))) protectedInput = true;
          else {
            InputScope* values = nullptr; UINT count = 0;
            if (FAILED(scope->GetInputScopes(&values, &count)) || (count && !values)) protectedInput = true;
            else for (UINT i = 0; i < count; ++i) {
              if (ProtectedInputScope(values[i])) protectedInput = true;
              if (values[i] == IS_PRIVATE) privateInput = true;
            }
            CoTaskMemFree(values);
          }
        } else if (SUCCEEDED(result) && value.vt != VT_EMPTY && value.vt != VT_NULL && value.vt != VT_UNKNOWN) protectedInput = true;
        VariantClear(&value);
      };
      Ptr<ITfReadOnlyProperty> appScope;
      if (SUCCEEDED(context->GetAppProperty(GUID_PROP_INPUTSCOPE, &appScope.p)) && appScope.p) inspectScope(appScope.p);
      Ptr<ITfProperty> systemScope;
      if (SUCCEEDED(context->GetProperty(GUID_PROP_INPUTSCOPE, &systemScope.p)) && systemScope.p) inspectScope(systemScope.p);
      return S_OK;
    });
    HRESULT scopeResult = E_FAIL;
    HRESULT scopeRequest = S_OK;
    if (readCookie != TF_INVALID_COOKIE) scopeResult = scopeEdit->DoEditSession(readCookie);
    else scopeRequest = context->RequestEditSession(client_, scopeEdit, TF_ES_SYNC | TF_ES_READ, &scopeResult);
    scopeEdit->Release();
    if (SUCCEEDED(scopeRequest) && SUCCEEDED(scopeResult)) privateField_ = privateInput;
    // The shell can request an icon while the application already owns a TSF lock.
    // Keep the last inspected state for display; key handling still requires a successful read.
    if (!inspectBoundary && (FAILED(scopeRequest) || FAILED(scopeResult))) return inputAvailable_;
    return SUCCEEDED(scopeRequest) && SUCCEEDED(scopeResult) && !protectedInput;
  }

  // One message-only window dispatches both timers on the TSF thread.
  static constexpr UINT_PTR evaluationTimer = 1;
  static constexpr UINT_PTR bracketTimer = 2;
  HWND evaluationWindow_ = nullptr;
  void StopEvaluationTimer() { if (evaluationWindow_) KillTimer(evaluationWindow_, evaluationTimer); }
  static LRESULT CALLBACK EvaluationWindow(HWND window, UINT message, WPARAM wp, LPARAM lp) {
    auto* self = reinterpret_cast<TextService*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    if (message == WM_NCCREATE) {
      self = static_cast<TextService*>(reinterpret_cast<CREATESTRUCTW*>(lp)->lpCreateParams);
      SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self));
    }
    if (message == WM_TIMER && self) {
      if (wp == bracketTimer) self->MovePendingBracketCaret();
      else if (wp == evaluationTimer) self->PollEvaluation();
      return 0;
    }
    return DefWindowProcW(window, message, wp, lp);
  }
  void EnsureCallbackWindow() {
    if (!evaluationWindow_) {
      WNDCLASSW type{}; type.hInstance = module; type.lpfnWndProc = EvaluationWindow; type.lpszClassName = L"MeltypeNativeEvaluation";
      RegisterClassW(&type);
      evaluationWindow_ = CreateWindowExW(0, type.lpszClassName, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, module, this);
    }
  }
  void ScheduleEvaluation(bool pending) {
    if (!pending) { StopEvaluationTimer(); return; }
    EnsureCallbackWindow();
    if (evaluationWindow_) SetTimer(evaluationWindow_, evaluationTimer, 40, nullptr);
  }
  void PollEvaluation() {
    if (!thread_ || !composition_->Active() || finishing_->pending || !japanese_) { StopEvaluationTimer(); return; }
    auto* context = composition_->Context();
    if (!HasFocus(context) || !ContextAllowsInput(context, true)) { FinishCurrent(); return; }
    Reply reply;
    if (!channel_.Call(5, 0, 0, 0, privateField_ ? 64 : 0, reply)) { StopEvaluationTimer(); return; }
    // This callback runs on the TSF apartment. No worker touches the document.
    if (!ApplyReply(context, reply, false)) FinishCurrent();
  }

  // Bracket tracking: the inside boundary survives insertion. The caret move
  // has a separate lifetime because it runs after the edit session returns.
  Ptr<ITfRange> bracketCaret_;
  Ptr<ITfRange> bracketStart_;
  WCHAR closingBracket_ = 0;
  bool movingOutside_ = false;
  Ptr<ITfRange> pendingBracketCaret_;
  Ptr<ITfContext> pendingBracketContext_;

  // Standard EDIT exposes a transient composition-only TSF range. After EndComposition
  // validate the actual control, selection and delimiters before moving its caret.
  HWND bracketEdit_ = nullptr;
  DWORD editInside_ = 0;
  WCHAR openingBracket_ = 0;

  bool TrackingBracket() const { return bracketStart_.p || bracketEdit_; }
  bool PendingEntry(ITfContext* context) const {
    return pendingBracketCaret_.p && !movingOutside_ && pendingBracketContext_.p == context;
  }
  static HWND FocusedEdit() {
    HWND window = GetFocus();
    WCHAR name[16]{};
    if (!window || GetWindowThreadProcessId(window, nullptr) != GetCurrentThreadId() ||
        !GetClassNameW(window, name, 16) || lstrcmpiW(name, L"Edit") ||
        (GetWindowLongPtrW(window, GWL_STYLE) & (ES_PASSWORD | ES_READONLY))) return nullptr;
    return window;
  }
  bool EditPair(DWORD& caret, bool initial = false) {
    if (!bracketEdit_ || FocusedEdit() != bracketEdit_) return false;
    DWORD end = 0;
    SendMessageW(bracketEdit_, EM_GETSEL, reinterpret_cast<WPARAM>(&caret), reinterpret_cast<LPARAM>(&end));
    if (end != caret || !caret || (initial && caret < 2)) return false;
    DWORD inside = initial ? caret - 1 : editInside_;
    DWORD close = initial ? caret - 1 : caret;
    if (!inside || close < inside) return false;
    auto line = SendMessageW(bracketEdit_, EM_LINEFROMCHAR, close, 0);
    auto offset = SendMessageW(bracketEdit_, EM_LINEINDEX, line, 0);
    if (offset < 0 || static_cast<DWORD>(offset) >= inside || close - offset >= 4096) return false;
    WCHAR buffer[4096] = {4096};
    auto length = SendMessageW(bracketEdit_, EM_GETLINE, line, reinterpret_cast<LPARAM>(buffer));
    return length > close - offset && buffer[inside - 1 - offset] == openingBracket_ &&
        buffer[close - offset] == closingBracket_;
  }
  void ForgetBracket() {
    bracketEdit_ = nullptr;
    editInside_ = 0;
    if (bracketStart_.p) { bracketStart_.p->Release(); bracketStart_.p = nullptr; }
    closingBracket_ = 0;
  }
  bool AtBracket(TfEditCookie cookie, ITfContext* context, ITfRange* selection) const {
    LONG diff = 0;
    BOOL empty = FALSE;
    if (!bracketStart_.p || FAILED(selection->IsEmpty(cookie, &empty)) || !empty ||
        FAILED(selection->CompareStart(cookie, bracketStart_.p, TF_ANCHOR_START, &diff))) return false;
    return diff == 0 || (PendingEntry(context) &&
        SUCCEEDED(selection->CompareStart(cookie, pendingBracketCaret_.p, TF_ANCHOR_END, &diff)) && diff == 0);
  }
  // Limit the move to the original document, immediately before its closing character.
  bool PrepareExit(TfEditCookie cookie, ITfRange* content) {
    LONG diff = 0, moved = 0;
    WCHAR next = 0; ULONG read = 0;
    Ptr<ITfRange> close;
    if (!bracketStart_.p || FAILED(content->CompareStart(cookie, bracketStart_.p, TF_ANCHOR_START, &diff)) ||
        diff != 0 || FAILED(content->Clone(&close.p)) || FAILED(close->Collapse(cookie, TF_ANCHOR_END)) ||
        FAILED(close->ShiftEnd(cookie, 1, &moved, nullptr)) || moved != 1 ||
        FAILED(close->GetText(cookie, 0, &next, 1, &read)) || read != 1 || next != closingBracket_) return false;
    bracketCaret_.p = close.p; close.p = nullptr;
    movingOutside_ = true;
    return true;
  }

  void TrackBracketPair(TfEditCookie cookie, const std::wstring& text, HRESULT hr) {
    ForgetBracket();
    movingOutside_ = false;
    if (FAILED(hr) || !bracketCaret_.p) return;
    if (!testing_ && (bracketEdit_ = FocusedEdit()) != nullptr) {
      openingBracket_ = text.front();
      closingBracket_ = text.back();
      return;
    }
    if (FAILED(bracketCaret_->Clone(&bracketStart_.p))) return;
    LONG moved = 0;
    if (FAILED(bracketStart_->ShiftStart(cookie, 1, &moved, nullptr)) || moved != 1 ||
        FAILED(bracketStart_->Collapse(cookie, TF_ANCHOR_START))) {
      ForgetBracket();
      return;
    }
    // Keep the inside boundary before text inserted by the next composition.
    bracketStart_->SetGravity(cookie, TF_GRAVITY_BACKWARD, TF_GRAVITY_BACKWARD);
    closingBracket_ = text.back();
  }

  HRESULT CommitText(ITfContext* context, TfEditCookie cookie, const std::wstring& text,
                     bool insideBrackets, bool enter) {
    Ptr<ITfRange> content;
    ITfRange** range = nullptr;
    if (insideBrackets) range = &bracketCaret_.p;
    else if (enter && TrackingBracket()) range = &content.p;
    HRESULT hr = composition_->Commit(context, cookie, text, range);
    if (insideBrackets) {
      TrackBracketPair(cookie, text, hr);
    } else if (bracketEdit_) {
      if (SUCCEEDED(hr) && content.p) {
        bracketCaret_.p = content.p; content.p = nullptr;
        movingOutside_ = true;
      } else ForgetBracket();
    } else if (bracketStart_.p) {
      if (SUCCEEDED(hr) && content.p) PrepareExit(cookie, content.p);
      ForgetBracket();
    }
    return hr;
  }

  // Enter with no active composition. Only consume the key when handled.
  bool ExitEmptyEditPair() {
    if (pendingBracketCaret_.p) MovePendingBracketCaret();
    DWORD pos = 0;
    if (!EditPair(pos) || pos != editInside_) { ForgetBracket(); return false; }
    HWND edit = bracketEdit_;
    const bool narrow = openingBracket_ == L'（' && closingBracket_ == L'）';
    ForgetBracket();
    if (narrow) {
      SendMessageW(edit, EM_SETSEL, pos - 1, pos + 1);
      SendMessageW(edit, EM_REPLACESEL, TRUE, reinterpret_cast<LPARAM>(L"()"));
    } else SendMessageW(edit, EM_SETSEL, pos + 1, pos + 1);
    return true;
  }
  // Chromium replaces only up to the caret when TSF edits a range spanning it.
  // Select the verified pair in the renderer, then replace it in one input batch.
  static bool NarrowChromiumPair(bool atEnd) {
    HWND window = GetForegroundWindow();
    if (!window || GetWindowThreadProcessId(window, nullptr) != GetCurrentThreadId()) return false;
    if (PhysicalModifierDown()) return false;
    INPUT batch[12]{};
    UINT count = 0;
    auto key = [&](WORD vk, WORD scan, DWORD flags) {
      auto& event = batch[count++];
      event.type = INPUT_KEYBOARD;
      event.ki.wVk = vk;
      event.ki.wScan = scan;
      event.ki.dwFlags = flags;
      event.ki.dwExtraInfo = replayMarker;
    };
    auto press = [&](WORD vk, WORD scan, DWORD flags) {
      key(vk, scan, flags);
      key(vk, scan, flags | KEYEVENTF_KEYUP);
    };
    if (!atEnd) press(VK_RIGHT, 0, KEYEVENTF_EXTENDEDKEY);
    key(VK_SHIFT, 0, 0);
    press(VK_LEFT, 0, KEYEVENTF_EXTENDEDKEY);
    press(VK_LEFT, 0, KEYEVENTF_EXTENDEDKEY);
    key(VK_SHIFT, 0, KEYEVENTF_KEYUP);
    press(0, L'(', KEYEVENTF_UNICODE);
    press(0, L')', KEYEVENTF_UNICODE);
    return SendInput(count, batch, sizeof(INPUT)) == count;
  }
  bool ExitEmptyTsfPair(ITfContext* context) {
    const bool pending = PendingEntry(context);
    bool handled = false;
    bool chromiumPair = false, atEnd = false;
    auto* exit = new Edit([&](TfEditCookie cookie) {
      Ptr<ITfRange> selection;
      if (!ReadSelection(context, cookie, selection) || !AtBracket(cookie, context, selection.p)) return S_OK;
      if (closingBracket_ == L'）') {
        Ptr<ITfRange> pair;
        LONG moved = 0; WCHAR text[2]{}; ULONG read = 0;
        if (FAILED(bracketStart_->Clone(&pair.p)) || FAILED(pair->ShiftStart(cookie, -1, &moved, nullptr)) || moved != -1 ||
            FAILED(pair->ShiftEnd(cookie, 1, &moved, nullptr)) || moved != 1 ||
            FAILED(pair->GetText(cookie, 0, text, 2, &read)) || read != 2 || text[0] != L'（' || text[1] != L'）') return S_OK;
        WCHAR name[64]{};
        if (!testing_ && GetClassNameW(GetForegroundWindow(), name, 64) &&
            wcsncmp(name, L"Chrome_WidgetWin_", 17) == 0) {
          LONG diff = 0;
          if (FAILED(selection->CompareStart(cookie, pair.p, TF_ANCHOR_END, &diff))) return S_OK;
          atEnd = diff == 0;
          chromiumPair = true;
          return S_OK;
        }
        HRESULT hr = pair->SetText(cookie, 0, L"()", 2);
        if (FAILED(hr)) return hr;
        handled = true;
        hr = pair->Collapse(cookie, TF_ANCHOR_END);
        if (FAILED(hr)) return hr;
        TF_SELECTION target{pair.p,{TF_AE_NONE,FALSE}};
        return context->SetSelection(cookie, 1, &target);
      }
      if (pending) handled = true;
      else handled = PrepareExit(cookie, selection.p);
      return S_OK;
    });
    HRESULT status = E_FAIL;
    context->RequestEditSession(client_, exit, TF_ES_SYNC | TF_ES_READWRITE, &status);
    exit->Release();
    if (chromiumPair && SUCCEEDED(status)) handled = NarrowChromiumPair(atEnd);
    CancelBracketCaret();
    ForgetBracket();
    if (bracketCaret_.p) ScheduleBracketCaret(context);
    return handled;
  }

  // Deferred movement after inserting a pair or committing its contents.
  void CancelBracketCaret() {
    if (evaluationWindow_) KillTimer(evaluationWindow_, bracketTimer);
    if (pendingBracketCaret_.p) { pendingBracketCaret_.p->Release(); pendingBracketCaret_.p = nullptr; }
    if (pendingBracketContext_.p) { pendingBracketContext_.p->Release(); pendingBracketContext_.p = nullptr; }
  }
  void ScheduleBracketCaret(ITfContext* context) {
    CancelBracketCaret();
    pendingBracketCaret_.p = bracketCaret_.p; bracketCaret_.p = nullptr;
    pendingBracketContext_.p = context; context->AddRef();
    EnsureCallbackWindow();
    if (!evaluationWindow_ || !SetTimer(evaluationWindow_, bracketTimer, 40, nullptr)) CancelBracketCaret();
  }
  void MovePendingBracketCaret() {
    // A synthetic arrow must not become Shift+Left/Ctrl+Left in the application.
    if (!testing_ && PhysicalModifierDown()) return;
    if (evaluationWindow_) KillTimer(evaluationWindow_, bracketTimer);
    Ptr<ITfRange> caret; caret.p = pendingBracketCaret_.p; pendingBracketCaret_.p = nullptr;
    Ptr<ITfContext> context; context.p = pendingBracketContext_.p; pendingBracketContext_.p = nullptr;
    if (!caret.p || !context.p || !thread_ || composition_->Active() || finishing_->pending || !japanese_) return;
    if (!HasFocus(context.p)) return;
    if (bracketEdit_) {
      DWORD pos = 0;
      if (!EditPair(pos, !movingOutside_)) { ForgetBracket(); return; }
      if (movingOutside_) {
        ForgetBracket();
        SendMessageW(GetFocus(), EM_SETSEL, pos + 1, pos + 1);
      } else {
        editInside_ = pos - 1;
        SendMessageW(bracketEdit_, EM_SETSEL, editInside_, editInside_);
      }
      return;
    }
    WORD arrow = 0;
    auto* move = new Edit([&](TfEditCookie cookie) {
      Ptr<ITfRange> selection;
      BOOL empty = FALSE; LONG fromStart = 0, fromEnd = 0;
      if (!ReadSelection(context.p, cookie, selection) ||
          FAILED(selection->IsEmpty(cookie,&empty)) || !empty ||
          FAILED(selection->CompareStart(cookie,caret.p,TF_ANCHOR_START,&fromStart)) || fromStart < 0 ||
          FAILED(selection->CompareEnd(cookie,caret.p,TF_ANCHOR_END,&fromEnd)) || fromEnd > 0) return S_OK;
      if (!testing_) {
        // Let the application's normal key handling update its caret and its
        // IMM/TSF bridge together. SetSelection alone is later overwritten by EDIT.
        arrow = !movingOutside_ && fromEnd == 0 ? VK_LEFT : fromStart == 0 ? VK_RIGHT : 0;
        return S_OK;
      }
      HRESULT result = caret->Collapse(cookie, TF_ANCHOR_END);
      if (movingOutside_) {
        if (FAILED(result)) return result;
        TF_SELECTION target{caret.p,{TF_AE_NONE,FALSE}};
        return context->SetSelection(cookie,1,&target);
      }
      LONG shifted = 0;
      if (SUCCEEDED(result)) result = caret->ShiftStart(cookie, -1, &shifted, nullptr);
      if (FAILED(result) || shifted != -1) return E_ABORT;
      result = caret->Collapse(cookie, TF_ANCHOR_START);
      if (SUCCEEDED(result)) { TF_SELECTION target{caret.p,{TF_AE_NONE,FALSE}}; result = context->SetSelection(cookie,1,&target); }
      return result;
    });
    HRESULT status = E_FAIL;
    context->RequestEditSession(client_, move, TF_ES_SYNC | TF_ES_READWRITE, &status);
    move->Release();
    if (arrow && SUCCEEDED(status)) {
      DWORD process = 0;
      DWORD thread = GetWindowThreadProcessId(GetForegroundWindow(), &process);
      if (process != GetCurrentProcessId() || thread != GetCurrentThreadId()) return;
      INPUT input[2]{};
      for (auto& key : input) { key.type = INPUT_KEYBOARD; key.ki.wVk = arrow; key.ki.dwExtraInfo = replayMarker; key.ki.dwFlags = KEYEVENTF_EXTENDEDKEY; }
      input[1].ki.dwFlags |= KEYEVENTF_KEYUP;
      SendInput(2, input, sizeof(INPUT));
    }
  }


  // Reconversion reads the selection. Direct detection reads the preceding
  // text and checks the same caret and text again before replacing it.
  static constexpr LONG directTextLimit = 256;
  static bool ReadPosition(ITfRange* range, LONG& position) {
    Ptr<ITfRangeACP> acp;
    LONG length = 0;
    return SUCCEEDED(range->QueryInterface(IID_ITfRangeACP, reinterpret_cast<void**>(&acp.p))) &&
        SUCCEEDED(acp->GetExtent(&position, &length));
  }
  bool ReadConversionInput(ITfContext* context, bool reconvert, std::wstring& selectionText, LONG& position) {
    std::wstring beforeText;
    auto* reader = new Edit([&](TfEditCookie cookie) {
      Ptr<ITfRange> range;
      BOOL empty = FALSE;
      if (!ReadSelection(context, cookie, range) || FAILED(range->IsEmpty(cookie, &empty))) return E_FAIL;
      if (reconvert) {
        WCHAR buffer[4097]{};
        ULONG read = 0;
        if (empty || FAILED(range->GetText(cookie, 0, buffer, 4097, &read)) || read > 4096) return E_FAIL;
        selectionText.assign(buffer, read);
      } else {
        if (!empty || !ReadPosition(range.p, position)) return E_FAIL;
        LONG shifted = 0;
        if (FAILED(range->ShiftStart(cookie, -directTextLimit, &shifted, nullptr))) return E_FAIL;
        WCHAR buffer[directTextLimit]{};
        ULONG read = 0;
        if (FAILED(range->GetText(cookie, 0, buffer, directTextLimit, &read))) return E_FAIL;
        beforeText.assign(buffer, read);
      }
      return S_OK;
    });
    HRESULT result = E_FAIL;
    HRESULT hr = context->RequestEditSession(client_, reader, TF_ES_SYNC | TF_ES_READ, &result);
    reader->Release();
    if (FAILED(hr) || FAILED(result)) {
      channel_.Close();
      directCaret_ = -1;
      return false;
    }
    if (reconvert) return true;
    directReadPosition_ = position;
    Reply status;
    const bool moved = directCaret_ >= 0 && position != directCaret_;
    return channel_.Call(4, 0, 0, 0, moved ? 16 : 0, status, beforeText);
  }
  HRESULT ReplaceDirectText(ITfContext* context, TfEditCookie cookie, const Reply& reply, size_t& index) {
    const auto& text = reply.actions[index].text;
    size_t replacement = index + 1;
    while (replacement < reply.actions.size() && reply.actions[replacement].kind == 2) ++replacement;
    if (composition_->Active() || text.empty() || text.size() > directTextLimit ||
        replacement >= reply.actions.size() || reply.actions[replacement].kind != 0) return E_ABORT;

    Ptr<ITfRange> range;
    BOOL empty = FALSE;
    LONG start = 0;
    if (!ReadSelection(context, cookie, range) || FAILED(range->IsEmpty(cookie, &empty)) || !empty ||
        !ReadPosition(range.p, start) || start != directReadPosition_) return E_ABORT;
    Ptr<ITfRange> originalCaret;
    HRESULT hr = range->Clone(&originalCaret.p);
    if (FAILED(hr)) return hr;
    LONG shifted = 0;
    const LONG offset = -static_cast<LONG>(text.size());
    if (FAILED(range->ShiftStart(cookie, offset, &shifted, nullptr)) || shifted != offset) return E_ABORT;
    WCHAR buffer[directTextLimit]{};
    ULONG read = 0;
    if (FAILED(range->GetText(cookie, 0, buffer, directTextLimit, &read)) || std::wstring(buffer, read) != text)
      return E_ABORT;

    // Replace as a composition only after the application accepts it. Deleting
    // the old letters first would lose them when StartComposition is rejected.
    TF_SELECTION replace{range.p, {TF_AE_NONE, FALSE}};
    hr = context->SetSelection(cookie, 1, &replace);
    if (SUCCEEDED(hr)) hr = composition_->Update(context, cookie, reply.actions[replacement].text);
    if (FAILED(hr)) {
      if (composition_->Active()) composition_->Cancel(context, cookie);
      TF_SELECTION restore{originalCaret.p, {TF_AE_NONE, FALSE}};
      context->SetSelection(cookie, 1, &restore);
      return hr;
    }
    preedit_ = reply.actions[replacement].text;
    index = replacement;
    return hr;
  }

  // Key filtering and dispatch.
  bool Eligible(ITfContext* context, WPARAM vk) {
    if (ReplayedByMeltype()) return false;
    if (!context || vk >= 256 || finishing_->pending) return false;
    // The application can end a composition after a mouse/caret operation.
    // Discard the corresponding controller session before accepting new typing.
    if (!composition_->Active() && !preedit_.empty()) {
      channel_.Close(); preedit_.clear(); captured_.fill(false);
      HidePopup();
    }
    if (!ContextAllowsInput(context, true)) return false;
    if (bracketEdit_ && !composition_->Active() && !pendingBracketCaret_.p) {
      DWORD pos = 0;
      if (!EditPair(pos) || pos != editInside_) ForgetBracket();
    }
    if (TrackingBracket() && PlainEnter(vk)) return true;
    if (Toggle(vk)) return true;
    if (japanese_ && composition_->Active()) return true;
    if (ShortcutModifierDown()) return false;
    if (!japanese_) {
      Reply status; WCHAR path[MAX_PATH]{}; GetModuleFileNameW(nullptr, path, MAX_PATH);
      std::wstring process(path); auto split = process.find_last_of(L"\\/"); if (split != std::wstring::npos) process.erase(0, split + 1);
      return channel_.Call(2, 0, 0, 0, 0, status, process) && status.directDetection &&
          ((vk >= 'A' && vk <= 'Z') || vk == VK_SPACE || vk == VK_OEM_MINUS || vk == VK_OEM_PERIOD || vk == VK_OEM_COMMA);
    }
    if (vk == VK_CONVERT) return true;
    if (vk == VK_SPACE && GetKeyState(VK_SHIFT) < 0) return true;
    return (vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9') || (vk >= VK_NUMPAD0 && vk <= VK_NUMPAD9) ||
      vk == VK_OEM_1 || vk == VK_OEM_PLUS ||
      ((vk == VK_OEM_4 || vk == VK_OEM_6) && (testing_ || GetKeyState(VK_SHIFT) >= 0)) ||
      ((vk == VK_OEM_COMMA || vk == VK_OEM_PERIOD) && (testing_ || GetKeyState(VK_SHIFT) >= 0));
  }
  HRESULT Key(ITfContext* context, WPARAM vk, LPARAM lparam, bool up, BOOL* eaten) {
    *eaten = FALSE;
    if (ReplayedByMeltype()) return S_OK;
    if (!up && TrackingBracket() && PlainEnter(vk) && !composition_->Active() && !finishing_->pending) {
      const bool handled = bracketEdit_ ? ExitEmptyEditPair() : ExitEmptyTsfPair(context);
      if (handled) { captured_[vk] = true; *eaten = TRUE; }
      return S_OK;
    }
    if (!up && pendingBracketCaret_.p) {
      if ((vk >= VK_LEFT && vk <= VK_DOWN) || vk == VK_HOME || vk == VK_END || vk == VK_ESCAPE) CancelBracketCaret();
      else MovePendingBracketCaret();
    }
    if (vk >= 256 || (up ? !captured_[vk] : !Eligible(context, vk))) return S_OK;
    if (Toggle(vk)) {
      if (!up) {
        SetInputMode(vk == VK_IME_ON ? true : vk == VK_IME_OFF ? false : !japanese_);
      }
      *eaten = TRUE;
      captured_[vk] = !up;
      return S_OK;
    }
    if (composition_->Active() && composition_->Context() != context) FinishCurrent();
    if (finishing_->pending) return S_OK;
    BYTE keyboard[256]{};
    if (!testing_) GetKeyboardState(keyboard);
    WCHAR translated[8]{};
    int scan = static_cast<int>((lparam >> 16) & 0xff);
    int count = up ? 0 : ToUnicodeEx(static_cast<UINT>(vk), scan, keyboard, translated, 8, 4, GetKeyboardLayout(0));
    WCHAR character = count == 1 ? translated[0] : 0;
    std::wstring selectionText;
    LONG position = -1;
    const bool reconvert = !up && vk == VK_CONVERT && !composition_->Active();
    if (!up && (!japanese_ || reconvert) && !ReadConversionInput(context, reconvert, selectionText, position))
      return S_OK;
    Reply reply;
    if (!channel_.Call(reconvert ? 3 : 0, static_cast<int>(vk), scan, character, (up ? 1 : 0) | (keyboard[VK_SHIFT] & 0x80 ? 2 : 0) | (snippetBoundary_ ? 4 : 0) | (!japanese_ ? 8 : 0) | (privateField_ ? 64 : 0), reply, selectionText)) {
      FinishCurrent(); captured_.fill(false); return S_OK;
    }
    const bool applied = ApplyReply(context, reply, !up && PlainEnter(vk));
    // Application/IMM notifications can restore the selection after this key returns.
    // Move once after the message queue has settled, without replaying Enter.
    if (applied && bracketCaret_.p) ScheduleBracketCaret(context);
    if (bracketCaret_.p) { bracketCaret_.p->Release(); bracketCaret_.p = nullptr; }
    if (!applied) { channel_.Close(); FinishCurrent(); captured_.fill(false); return S_OK; }
    if (reply.switchToJapanese) { SetInputModeAfterDetection(); directCaret_ = -1; }
    else if (!up && !japanese_) directCaret_ = position >= 0 && reply.replay && character >= L' ' ? position + 1 : -1;
    *eaten = !reply.replay;
    captured_[vk] = !up && *eaten;
    return S_OK;
  }

  // Key events and asynchronous candidate results use the same synchronous TSF edit.
  bool ApplyReply(ITfContext* context, const Reply& reply, bool enter) {
    auto* edit = new Edit([this, context, reply, enter](TfEditCookie cookie) {
      return Apply(context, cookie, reply, enter);
    });
    HRESULT status = E_FAIL;
    HRESULT hr = context->RequestEditSession(client_, edit, TF_ES_SYNC | TF_ES_READWRITE, &status);
    edit->Release();
    return SUCCEEDED(hr) && SUCCEEDED(status);
  }
  HRESULT Apply(ITfContext* context, TfEditCookie cookie, const Reply& reply, bool enter) {
    for (size_t index = 0; index < reply.actions.size(); ++index) {
      const auto& action = reply.actions[index];
      HRESULT hr = E_INVALIDARG;
      if (action.kind == 0) { hr = composition_->Update(context, cookie, action.text); preedit_ = action.text; }
      else if (action.kind == 1) {
        bool insideBrackets = index + 1 < reply.actions.size() && reply.actions[index + 1].kind == 4 && reply.actions[index + 1].text == L"left";
        if (insideBrackets && action.text.size() != 2) return E_INVALIDARG;
        hr = CommitText(context, cookie, action.text, insideBrackets, enter);
        if (insideBrackets) ++index;
        preedit_.clear();
      }
      else if (action.kind == 2) { hr = composition_->Cancel(context, cookie); preedit_.clear(); }
      else if (action.kind == 3) hr = ReplaceDirectText(context, cookie, reply, index);
      if (FAILED(hr)) return hr;
    }
    visible_ = reply;
    // Both key replies and polled replies schedule their next evaluation here.
    ScheduleEvaluation(reply.evaluationPending);
    UpdatePopup(context, cookie);
    return S_OK;
  }
  void FinishCurrent() {
    ForgetBracket();
    StopEvaluationTimer();
    CancelBracketCaret();
    HidePopup();
    if (finishing_->pending) return;
    if (!composition_->Active()) { channel_.Close(); return; }
    // Keep text already displayed in the document when focus or input language changes.
    auto* target = composition_->Context(); target->AddRef();
    auto targetOwner = std::shared_ptr<ITfContext>(target, [](ITfContext* p) { p->Release(); });
    auto* composition = composition_; composition->AddRef();
    auto compositionOwner = std::shared_ptr<meltype::NativeComposition>(composition, [](meltype::NativeComposition* p) { p->Release(); });
    std::wstring text = preedit_;
    auto state = finishing_;
    state->pending = true;
    auto* edit = new Edit([targetOwner, compositionOwner, text, state](TfEditCookie cookie) {
      HRESULT hr = compositionOwner->Commit(targetOwner.get(), cookie, text);
      state->pending = false;
      return hr;
    });
    HRESULT result = E_FAIL;
    HRESULT requested = target->RequestEditSession(client_, edit, TF_ES_ASYNCDONTCARE | TF_ES_READWRITE, &result);
    if (FAILED(requested) || FAILED(result)) state->pending = false;
    edit->Release();
    channel_.Close(); preedit_.clear(); captured_.fill(false);
  }

  // Candidate window layout and painting.
  static LRESULT CALLBACK Window(HWND window, UINT message, WPARAM wp, LPARAM lp) {
    auto* self = reinterpret_cast<TextService*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    if (message == WM_NCCREATE) { self = static_cast<TextService*>(reinterpret_cast<CREATESTRUCTW*>(lp)->lpCreateParams); SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self)); }
    if (message == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
    if (message == WM_PAINT && self) {
      PAINTSTRUCT paint; HDC dc = BeginPaint(window, &paint);
      RECT area; GetClientRect(window, &area); FillRect(dc, &area, reinterpret_cast<HBRUSH>(GetStockObject(WHITE_BRUSH)));
      HFONT font = CreateFontW(-16, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, L"Segoe UI");
      auto old = SelectObject(dc, font); SetBkMode(dc, TRANSPARENT); SetTextColor(dc, RGB(35, 39, 47));
      int first = std::max(0, self->visible_.selected) / 9 * 9;
      int header = self->visible_.typed.empty() ? 0 : 24;
      if (header) {
        RECT row{6, 4, area.right - 6, 28}; SetTextColor(dc, RGB(95, 99, 107));
        DrawTextW(dc, self->visible_.typed.c_str(), static_cast<int>(self->visible_.typed.size()), &row, DT_LEFT | DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS);
        SetTextColor(dc, RGB(35, 39, 47));
      }
      for (int i = first; i < static_cast<int>(self->visible_.candidates.size()) && i < first + 9; ++i) {
        RECT row{6, 4 + header + (i - first) * 24, area.right - 6, 28 + header + (i - first) * 24};
        if (i == self->visible_.selected) { HBRUSH brush = CreateSolidBrush(RGB(228, 240, 255)); FillRect(dc, &row, brush); DeleteObject(brush); }
        auto value = std::to_wstring(i - first + 1) + L"  " + self->visible_.candidates[i];
        DrawTextW(dc, value.c_str(), static_cast<int>(value.size()), &row, DT_LEFT | DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX);
      }
      SelectObject(dc, old); DeleteObject(font); EndPaint(window, &paint); return 0;
    }
    return DefWindowProcW(window, message, wp, lp);
  }
  void UpdatePopup(ITfContext* context, TfEditCookie cookie) {
    if (testing_) return;
    if (!visible_.converting || (visible_.candidates.empty() && visible_.typed.empty()) || !composition_->Active()) { HidePopup(); return; }
    Ptr<ITfContextView> view;
    Ptr<ITfRange> range;
    RECT rect{}; BOOL clipped = FALSE;
    if (FAILED(context->GetActiveView(&view.p)) || FAILED(composition_->Context()->GetStart(cookie, &range.p))) { PopupLayoutResult(E_FAIL, {}); return; }
    Ptr<ITfRange> selection;
    ITfRange* anchor = ReadSelection(context, cookie, selection) ? selection.p : range.p;
    PopupLayoutResult(view->GetTextExt(cookie, anchor, &rect, &clipped), rect);
  }
  void PopupLayoutResult(HRESULT result, const RECT& anchor) {
    // Candidate data already changed. Keep geometry in sync even if the editor
    // has not calculated its next layout yet; never reuse a previous composition.
    if (FAILED(result) || anchor.bottom <= anchor.top) {
      if (popupAnchorValid_) ShowPopup(popupAnchor_);
      else HidePopup();
      return;
    }
    ShowPopup(anchor);
  }
  void HidePopup() {
    popupAnchorValid_ = false;
    if (popup_) ShowWindow(popup_, SW_HIDE);
  }
  void ShowPopup(const RECT& anchor) {
    if (!popup_) {
      WNDCLASSW type{}; type.hInstance = module; type.lpfnWndProc = Window; type.lpszClassName = L"MeltypeNativeCandidates";
      RegisterClassW(&type);
      popup_ = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST, type.lpszClassName, L"", WS_POPUP | WS_BORDER, 0, 0, 300, 220, nullptr, nullptr, module, this);
    }
    int rows = std::min(9, static_cast<int>(visible_.candidates.size()) - std::max(0, visible_.selected) / 9 * 9);

    MONITORINFO monitor{}; monitor.cbSize = sizeof(monitor);
    if (!GetMonitorInfoW(MonitorFromRect(&anchor, MONITOR_DEFAULTTONEAREST), &monitor)) return;
    const RECT& work = monitor.rcWork;
    int width = std::min(320, static_cast<int>(work.right - work.left));
    int height = std::min(std::max(0, rows) * 24 + (visible_.typed.empty() ? 0 : 24) + 8, static_cast<int>(work.bottom - work.top));
    int left = std::clamp(static_cast<int>(anchor.left), static_cast<int>(work.left), static_cast<int>(work.right) - width);
    int top = anchor.bottom + 2;
    if (top + height > work.bottom) top = anchor.top - height - 2;
    top = std::clamp(top, static_cast<int>(work.top), static_cast<int>(work.bottom) - height);
    if (!SetWindowPos(popup_, HWND_TOPMOST, left, top, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW)) { HidePopup(); return; }
    popupAnchor_ = anchor;
    popupAnchorValid_ = true;
    // Selecting another candidate often leaves the window bounds unchanged.
    // SetWindowPos alone does not schedule a paint in that case.
    InvalidateRect(popup_, nullptr, FALSE);
  }
};

class Factory final : public IClassFactory {
 public:
  Factory() { InterlockedIncrement(&liveObjects); }
  ~Factory() { InterlockedDecrement(&liveObjects); }
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** value) override { if (!value) return E_POINTER; *value = nullptr; if (iid != IID_IUnknown && iid != IID_IClassFactory) return E_NOINTERFACE; *value = static_cast<IClassFactory*>(this); AddRef(); return S_OK; }
  ULONG STDMETHODCALLTYPE AddRef() override { return ++refs_; }
  ULONG STDMETHODCALLTYPE Release() override { ULONG n = --refs_; if (!n) delete this; return n; }
  HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID iid, void** value) override { if (outer) return CLASS_E_NOAGGREGATION; auto* service = new(std::nothrow) TextService; if (!service) return E_OUTOFMEMORY; auto hr = service->QueryInterface(iid, value); service->Release(); return hr; }
  HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override { if (lock) InterlockedIncrement(&liveObjects); else InterlockedDecrement(&liveObjects); return S_OK; }
 private: ULONG refs_ = 1;
};
}
extern "C" BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID) { if (reason == DLL_PROCESS_ATTACH) { module = instance; DisableThreadLibraryCalls(instance); } return TRUE; }
extern "C" __declspec(dllexport) HRESULT WINAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** value) { if (clsid != CLSID_MeltypeNative) return CLASS_E_CLASSNOTAVAILABLE; auto* factory = new(std::nothrow) Factory; if (!factory) return E_OUTOFMEMORY; auto hr = factory->QueryInterface(iid, value); factory->Release(); return hr; }
extern "C" __declspec(dllexport) HRESULT WINAPI DllCanUnloadNow() { return liveObjects == 0 ? S_OK : S_FALSE; }
extern "C" __declspec(dllexport) HRESULT WINAPI CreateMeltypeNativeForTest(ITfTextInputProcessor** service) { if (!service) return E_POINTER; *service = new(std::nothrow) TextService(true); return *service ? S_OK : E_OUTOFMEMORY; }
extern "C" __declspec(dllexport) void WINAPI MeltypeSetPipeForTest(ITfTextInputProcessor* service, const WCHAR* name) {
  if (service) static_cast<TextService*>(service)->SetTestPipe(name);
}
extern "C" __declspec(dllexport) BOOL WINAPI MeltypeProtectedInputScopeForTest(InputScope scope) { return ProtectedInputScope(scope); }
extern "C" __declspec(dllexport) BOOL WINAPI MeltypeTrustedServerForTest(HANDLE pipe) { return TrustedServer(pipe); }
extern "C" __declspec(dllexport) BOOL WINAPI MeltypeSearchConversionForTest(const WCHAR* pipeName) {
  if(!pipeName) return FALSE;
  Channel channel(L"\\\\.\\pipe\\"+std::wstring(pipeName));
  bool live=false, candidates=false, committed=false;
  for(auto character:std::wstring(L"nihongo")) {
    Reply reply;
    if(!channel.Call(0,character-L'a'+L'A',0,character,0,reply)) return FALSE;
    for(auto& action:reply.actions) if(action.kind==0 && !action.text.empty())live=true;
  }
  Reply conversion;
  if(!channel.Call(0,VK_SPACE,0,L' ',0,conversion)) return FALSE;
  candidates=!conversion.candidates.empty();
  Reply result;
  if(!channel.Call(0,VK_RETURN,0,0,0,result)) return FALSE;
  for(auto& action:result.actions) if(action.kind==1 && action.text.find(L"日本語")!=std::wstring::npos)committed=true;
  return live && candidates && committed;
}
extern "C" __declspec(dllexport) BOOL WINAPI MeltypeCandidateRefreshForTest() {
  auto* service = new TextService(true);
  bool result = service->CandidateRefreshForTest();
  service->Release();
  return result;
}
extern "C" __declspec(dllexport) BOOL WINAPI MeltypeCandidatePlacementForTest() {
  auto* service = new TextService(true);
  bool result = service->CandidatePlacementForTest();
  service->Release();
  return result;
}

namespace {
constexpr WCHAR comKey[] = L"Software\\Classes\\CLSID\\{F2D11628-2679-4DCC-9327-657EF2C1A450}";
bool ProtectedModulePath() {
  WCHAR programFiles[MAX_PATH], path[32768];
  if(FAILED(SHGetFolderPathW(nullptr,CSIDL_PROGRAM_FILES,nullptr,SHGFP_TYPE_CURRENT,programFiles)))return false;
  auto prefix=std::wstring(programFiles)+L"\\MeltypeNativeGoogle\\";
  DWORD length=GetModuleFileNameW(module,path,32768);
  return length>prefix.size() && length<32768 && _wcsnicmp(path,prefix.c_str(),prefix.size())==0;
}
HRESULT ComRegistration(bool remove, bool machine=false) {
  HKEY hive=machine?HKEY_LOCAL_MACHINE:HKEY_CURRENT_USER;
  if (remove) { LONG error = RegDeleteTreeW(hive, comKey); return error == ERROR_FILE_NOT_FOUND ? S_OK : HRESULT_FROM_WIN32(error); }
  WCHAR path[32768]; DWORD length = GetModuleFileNameW(module, path, 32768);
  if (!length || length >= 32768) return E_FAIL;
  HKEY root = nullptr, server = nullptr;
  LONG error = RegCreateKeyExW(hive, comKey, 0, nullptr, 0, KEY_WRITE | KEY_WOW64_64KEY, nullptr, &root, nullptr);
  if (error != ERROR_SUCCESS) return HRESULT_FROM_WIN32(error);
  const WCHAR description[] = L"Meltype Fork (Google)";
  error = RegSetValueExW(root, nullptr, 0, REG_SZ, reinterpret_cast<const BYTE*>(description), sizeof(description));
  if (error == ERROR_SUCCESS) error = RegCreateKeyExW(root, L"InprocServer32", 0, nullptr, 0, KEY_WRITE | KEY_WOW64_64KEY, nullptr, &server, nullptr);
  if (error == ERROR_SUCCESS) error = RegSetValueExW(server, nullptr, 0, REG_SZ, reinterpret_cast<const BYTE*>(path), (length + 1) * sizeof(WCHAR));
  const WCHAR apartment[] = L"Apartment";
  if (error == ERROR_SUCCESS) error = RegSetValueExW(server, L"ThreadingModel", 0, REG_SZ, reinterpret_cast<const BYTE*>(apartment), sizeof(apartment));
  if (server) RegCloseKey(server);
  RegCloseKey(root);
  return HRESULT_FROM_WIN32(error);
}
}
HRESULT RegisterServer(bool machine) {
  if(machine && !ProtectedModulePath())return E_ACCESSDENIED;
  HRESULT hr = ComRegistration(false,machine);
  if (FAILED(hr)) { ComRegistration(true,machine); return hr; }
  Ptr<ITfInputProcessorProfiles> profiles;
  hr = CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER, IID_ITfInputProcessorProfiles, reinterpret_cast<void**>(&profiles.p));
  bool registered = false;
  if (SUCCEEDED(hr)) {
    hr = profiles->Register(CLSID_MeltypeNative); registered = SUCCEEDED(hr);
    if (FAILED(hr)) std::fprintf(stderr, "ITfInputProcessorProfiles::Register failed: 0x%08lx\n", static_cast<unsigned long>(hr));
  }
  const WCHAR description[] = L"Meltype Fork (Google)";
  WCHAR path[32768]; DWORD length = GetModuleFileNameW(module, path, 32768);
  if (SUCCEEDED(hr)) hr = profiles->AddLanguageProfile(CLSID_MeltypeNative, 0x0411, GUID_MeltypeNativeProfile, description, static_cast<ULONG>(std::size(description) - 1), path, length, 0);
  Ptr<ITfCategoryMgr> categories;
  if (SUCCEEDED(hr)) hr = CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_ITfCategoryMgr, reinterpret_cast<void**>(&categories.p));
  if (SUCCEEDED(hr)) hr = categories->RegisterCategory(CLSID_MeltypeNative, GUID_TFCAT_TIP_KEYBOARD, CLSID_MeltypeNative);
  if (SUCCEEDED(hr)) hr = categories->RegisterCategory(CLSID_MeltypeNative, MeltypeSystrayCategory, CLSID_MeltypeNative);
  if (SUCCEEDED(hr)) hr = categories->RegisterCategory(CLSID_MeltypeNative, MeltypeInputModeCategory, CLSID_MeltypeNative);
  if (SUCCEEDED(hr) && machine) hr = categories->RegisterCategory(CLSID_MeltypeNative, MeltypeImmersiveCategory, CLSID_MeltypeNative);
  if (SUCCEEDED(hr)) hr = profiles->EnableLanguageProfile(CLSID_MeltypeNative, 0x0411, GUID_MeltypeNativeProfile, TRUE);
  if (SUCCEEDED(hr) && machine) hr=ComRegistration(true,false);
  if (FAILED(hr)) {
    if (categories.p) categories->UnregisterCategory(CLSID_MeltypeNative, GUID_TFCAT_TIP_KEYBOARD, CLSID_MeltypeNative);
    if (categories.p) categories->UnregisterCategory(CLSID_MeltypeNative, MeltypeSystrayCategory, CLSID_MeltypeNative);
    if (categories.p) categories->UnregisterCategory(CLSID_MeltypeNative, MeltypeInputModeCategory, CLSID_MeltypeNative);
    if (categories.p && machine) categories->UnregisterCategory(CLSID_MeltypeNative, MeltypeImmersiveCategory, CLSID_MeltypeNative);
    if (registered) profiles->Unregister(CLSID_MeltypeNative);
    ComRegistration(true,machine);
  }
  return hr;
}
HRESULT UnregisterServer(bool machine) {
  if(machine && !ProtectedModulePath())return E_ACCESSDENIED;
  Ptr<ITfInputProcessorProfiles> profiles;
  HRESULT hr = CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER, IID_ITfInputProcessorProfiles, reinterpret_cast<void**>(&profiles.p));
  if (FAILED(hr)) return hr;
  hr = profiles->Unregister(CLSID_MeltypeNative);
  if (FAILED(hr) && !machine) return hr;
  Ptr<ITfCategoryMgr> categories;
  if (SUCCEEDED(CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_ITfCategoryMgr, reinterpret_cast<void**>(&categories.p)))) {
    categories->UnregisterCategory(CLSID_MeltypeNative, GUID_TFCAT_TIP_KEYBOARD, CLSID_MeltypeNative);
    categories->UnregisterCategory(CLSID_MeltypeNative, MeltypeSystrayCategory, CLSID_MeltypeNative);
    categories->UnregisterCategory(CLSID_MeltypeNative, MeltypeInputModeCategory, CLSID_MeltypeNative);
    if(machine)categories->UnregisterCategory(CLSID_MeltypeNative, MeltypeImmersiveCategory, CLSID_MeltypeNative);
  }
  HRESULT removed=ComRegistration(true,machine);
  return FAILED(removed)?removed:hr;
}
extern "C" __declspec(dllexport) HRESULT WINAPI DllRegisterServer() {return RegisterServer(false);}
extern "C" __declspec(dllexport) HRESULT WINAPI DllUnregisterServer() {return UnregisterServer(false);}
extern "C" __declspec(dllexport) HRESULT WINAPI DllRegisterServerMachine() {return RegisterServer(true);}
extern "C" __declspec(dllexport) HRESULT WINAPI DllUnregisterServerMachine() {return UnregisterServer(true);}
