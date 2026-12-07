// BetterRDP.SessionEngine — TermService ServiceDll wrapper (x64).
// Architecture inspired by RDP Wrapper Library (Apache-2.0); see NOTICE.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <wintrust.h>
#include <softpub.h>
#include <string>
#include <vector>
#include <fstream>
#include <sstream>
#include <algorithm>
#include <cctype>

#pragma comment(lib, "wintrust.lib")
#pragma comment(lib, "crypt32.lib")
#pragma comment(lib, "version.lib")

typedef VOID (WINAPI *ServiceMain_t)(DWORD argc, LPTSTR* argv);

static HMODULE g_termsrv = nullptr;
static ServiceMain_t g_realServiceMain = nullptr;
static std::wstring g_selfDir;

static std::wstring Widen(const std::string& s)
{
    if (s.empty()) return {};
    int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0);
    std::wstring w(n, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), &w[0], n);
    return w;
}

static std::wstring ModuleDirectory(HMODULE module)
{
    wchar_t path[MAX_PATH];
    DWORD len = GetModuleFileNameW(module, path, MAX_PATH);
    if (len == 0 || len >= MAX_PATH) return {};
    std::wstring full(path, len);
    size_t slash = full.find_last_of(L"\\/");
    return slash == std::wstring::npos ? L"" : full.substr(0, slash + 1);
}

static void WriteLog(const std::wstring& line)
{
    std::wstring path = g_selfDir + L"BetterRDP.SessionEngine.log";
    HANDLE file = CreateFileW(path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, nullptr,
                              OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    SYSTEMTIME st{};
    GetLocalTime(&st);
    wchar_t prefix[64];
    swprintf_s(prefix, L"%04u-%02u-%02u %02u:%02u:%02u ",
               st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond);
    std::wstring out = prefix + line + L"\r\n";
    DWORD written = 0;
    WriteFile(file, out.data(), (DWORD)(out.size() * sizeof(wchar_t)), &written, nullptr);
    CloseHandle(file);
}

static std::string GetTermsrvFileVersion()
{
    wchar_t sys[MAX_PATH];
    GetSystemDirectoryW(sys, MAX_PATH);
    std::wstring path = std::wstring(sys) + L"\\termsrv.dll";
    DWORD handle = 0;
    DWORD size = GetFileVersionInfoSizeW(path.c_str(), &handle);
    if (size == 0) return {};
    std::vector<char> buffer(size);
    if (!GetFileVersionInfoW(path.c_str(), handle, size, buffer.data())) return {};
    VS_FIXEDFILEINFO* info = nullptr;
    UINT len = 0;
    if (!VerQueryValueW(buffer.data(), L"\\", (LPVOID*)&info, &len) || !info) return {};
    char ver[64];
    sprintf_s(ver, "%u.%u.%u.%u",
              HIWORD(info->dwFileVersionMS), LOWORD(info->dwFileVersionMS),
              HIWORD(info->dwFileVersionLS), LOWORD(info->dwFileVersionLS));
    return ver;
}

static bool ReadIniFile(const std::wstring& path, std::string& out)
{
    std::ifstream in(path, std::ios::binary);
    if (!in) return false;
    std::ostringstream ss;
    ss << in.rdbuf();
    out = ss.str();
    return true;
}

static std::string IniGet(const std::string& text, const std::string& section, const std::string& key)
{
    size_t pos = 0;
    while (true)
    {
        pos = text.find('[', pos);
        if (pos == std::string::npos) return {};
        size_t end = text.find(']', pos);
        if (end == std::string::npos) return {};
        std::string name = text.substr(pos + 1, end - pos - 1);
        while (!name.empty() && (name.front() == ' ' || name.front() == '\t')) name.erase(name.begin());
        while (!name.empty() && (name.back() == ' ' || name.back() == '\t')) name.pop_back();
        size_t next = text.find('[', end + 1);
        std::string body = text.substr(end + 1, (next == std::string::npos ? text.size() : next) - (end + 1));
        if (_stricmp(name.c_str(), section.c_str()) == 0)
        {
            std::istringstream lines(body);
            std::string line;
            while (std::getline(lines, line))
            {
                if (!line.empty() && line.back() == '\r') line.pop_back();
                size_t eq = line.find('=');
                if (eq == std::string::npos) continue;
                std::string k = line.substr(0, eq);
                std::string v = line.substr(eq + 1);
                while (!k.empty() && (k.back() == ' ' || k.back() == '\t')) k.pop_back();
                while (!k.empty() && (k.front() == ' ' || k.front() == '\t')) k.erase(k.begin());
                if (_stricmp(k.c_str(), key.c_str()) == 0) return v;
            }
            return {};
        }
        pos = end + 1;
    }
}

static unsigned long ParseHex(const std::string& s)
{
    if (s.empty()) return 0;
    return strtoul(s.c_str(), nullptr, 16);
}

static std::vector<unsigned char> ParseHexBytes(const std::string& s)
{
    std::vector<unsigned char> bytes;
    for (size_t i = 0; i + 1 < s.size(); )
    {
        while (i < s.size() && std::isspace((unsigned char)s[i])) ++i;
        if (i + 1 >= s.size()) break;
        char buf[3] = { s[i], s[i + 1], 0 };
        bytes.push_back((unsigned char)strtoul(buf, nullptr, 16));
        i += 2;
    }
    return bytes;
}

static bool WriteMemory(void* address, const void* data, size_t size)
{
    DWORD old = 0;
    if (!VirtualProtect(address, size, PAGE_EXECUTE_READWRITE, &old)) return false;
    memcpy(address, data, size);
    DWORD unused = 0;
    VirtualProtect(address, size, old, &unused);
    return true;
}

// Never open System32\\termsrv.dll for write — patches are RAM-only.
static bool VerifyTermsrvTrusted(const std::wstring& path)
{
    WINTRUST_FILE_INFO fileInfo{};
    fileInfo.cbStruct = sizeof(fileInfo);
    fileInfo.pcwszFilePath = path.c_str();
    fileInfo.hFile = nullptr;
    fileInfo.pgKnownSubject = nullptr;

    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    WINTRUST_DATA data{};
    data.cbStruct = sizeof(data);
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_NONE;
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.pFile = &fileInfo;
    data.dwStateAction = 0;
    data.dwProvFlags = 0;

    LONG status = WinVerifyTrust(reinterpret_cast<HWND>(INVALID_HANDLE_VALUE), &action, &data);
    return status == ERROR_SUCCESS;
}

static bool ApplyPatch(HMODULE termsrv, const std::string& ini, const std::string& version,
                       const char* enableKey, const char* offsetKey, const char* codeKey,
                       const char* oldKey)
{
    std::string enabled = IniGet(ini, version, enableKey);
    if (enabled != "1") return true; // skipped
    std::string offsetStr = IniGet(ini, version, offsetKey);
    std::string codeStr = codeKey ? IniGet(ini, version, codeKey) : std::string();
    if (offsetStr.empty())
    {
        WriteLog(L"Missing offset for patch key");
        return false;
    }
    unsigned long offset = ParseHex(offsetStr);
    auto* base = reinterpret_cast<unsigned char*>(termsrv);
    auto* target = base + offset;

    // Optional expected-bytes gate (INI *Old.x64) — refuse wrong-offset accidental corruption.
    if (oldKey)
    {
        std::string oldStr = IniGet(ini, version, oldKey);
        if (!oldStr.empty())
        {
            auto expected = ParseHexBytes(oldStr);
            if (expected.empty())
            {
                WriteLog(Widen(std::string("Invalid Old bytes for ") + enableKey));
                return false;
            }
            if (memcmp(target, expected.data(), expected.size()) != 0)
            {
                WriteLog(Widen(std::string("Old-bytes mismatch for ") + enableKey
                               + " — refusing in-memory write (wrong build/offset)."));
                return false;
            }
        }
    }

    if (!codeStr.empty())
    {
        auto bytes = ParseHexBytes(codeStr);
        if (bytes.empty()) return false;
        return WriteMemory(target, bytes.data(), bytes.size());
    }
    // Default single-byte NOP-style policy flips used by many INI dialects when code omitted:
    // leave memory unchanged if no code — safer than inventing bytes.
    WriteLog(Widen(std::string("Patch ") + enableKey + " offset=" + offsetStr + " has no code; skipped write"));
    return true;
}

static bool ApplyIniPatches(HMODULE termsrv, const std::string& ini, const std::string& version)
{
    bool ok = true;
    ok &= ApplyPatch(termsrv, ini, version, "LocalOnlyPatch.x64", "LocalOnlyOffset.x64", "LocalOnlyCode.x64", "LocalOnlyOld.x64");
    ok &= ApplyPatch(termsrv, ini, version, "SingleUserPatch.x64", "SingleUserOffset.x64", "SingleUserCode.x64", "SingleUserOld.x64");
    ok &= ApplyPatch(termsrv, ini, version, "DefPolicyPatch.x64", "DefPolicyOffset.x64", "DefPolicyCode.x64", "DefPolicyOld.x64");
    // SLInitHook requires a trampoline; when only offset is present without a hosted hook
    // function table we log and continue — full hook support lands with verified INI rows.
    std::string sl = IniGet(ini, version, "SLInitHook.x64");
    if (sl == "1")
    {
        WriteLog(L"SLInitHook.x64 requested — requires verified hook target; not applied in this build.");
    }
    return ok;
}

static bool InitializeEngine(HMODULE self)
{
    g_selfDir = ModuleDirectory(self);
    WriteLog(L"BetterRDP.SessionEngine starting");

    wchar_t sys[MAX_PATH];
    GetSystemDirectoryW(sys, MAX_PATH);
    std::wstring termsrvPath = std::wstring(sys) + L"\\termsrv.dll";

    // Hardening: never CreateFile(termsrv, GENERIC_WRITE). Only LoadLibrary + in-memory edits.
    const bool termsrvTrusted = VerifyTermsrvTrusted(termsrvPath);
    if (!termsrvTrusted)
    {
        WriteLog(L"termsrv.dll Authenticode check failed — will forward ServiceMain without patches");
    }

    g_termsrv = LoadLibraryW(termsrvPath.c_str());
    if (!g_termsrv)
    {
        WriteLog(L"LoadLibrary termsrv.dll failed");
        return false;
    }

    g_realServiceMain = (ServiceMain_t)GetProcAddress(g_termsrv, "ServiceMain");
    if (!g_realServiceMain)
    {
        WriteLog(L"GetProcAddress ServiceMain failed");
        return false;
    }

    std::string version = GetTermsrvFileVersion();
    WriteLog(Widen("termsrv FileVersion=" + version));

    if (!termsrvTrusted)
    {
        // Still host TermService, but refuse accidental patching of a modified/untrusted binary.
        WriteLog(L"Refusing in-memory patches: termsrv.dll is not trusted Authenticode");
        return true;
    }

    std::wstring iniPath = g_selfDir + L"BetterRDP.SessionEngine.ini";
    std::string ini;
    if (!ReadIniFile(iniPath, ini))
    {
        WriteLog(L"INI not found beside DLL — forwarding ServiceMain without patches");
        return true;
    }

    const bool hasPatches =
        !IniGet(ini, version, "SingleUserPatch.x64").empty()
        || !IniGet(ini, version, "DefPolicyPatch.x64").empty()
        || !IniGet(ini, version, "LocalOnlyPatch.x64").empty();
    if (version.empty() || !hasPatches)
    {
        WriteLog(Widen("No patch section for " + version));
        return true;
    }

    if (!ApplyIniPatches(g_termsrv, ini, version))
    {
        WriteLog(L"One or more patches failed");
    }
    else
    {
        WriteLog(L"Patches applied (RAM only)");
    }
    return true;
}

extern "C" __declspec(dllexport) VOID WINAPI ServiceMain(DWORD argc, LPTSTR* argv)
{
    if (!g_realServiceMain)
    {
        HMODULE self = nullptr;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                           (LPCWSTR)&ServiceMain, &self);
        if (!InitializeEngine(self)) return;
    }
    g_realServiceMain(argc, argv);
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(module);
        InitializeEngine(module);
    }
    return TRUE;
}
