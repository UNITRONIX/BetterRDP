// BetterRDP.SessionEngine — TermService ServiceDll wrapper (x64).
// Architecture inspired by RDP Wrapper Library (Apache-2.0); see NOTICE.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <wintrust.h>
#include <softpub.h>
#include <bcrypt.h>
#include <string>
#include <vector>
#include <fstream>
#include <sstream>
#include <algorithm>
#include <cctype>

#pragma comment(lib, "wintrust.lib")
#pragma comment(lib, "crypt32.lib")
#pragma comment(lib, "version.lib")
#pragma comment(lib, "bcrypt.lib")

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

static bool ReadFileBytes(const std::wstring& path, std::vector<unsigned char>& out)
{
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr,
                              OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file, &size) || size.QuadPart < 0 || size.QuadPart > (1 << 26))
    {
        CloseHandle(file);
        return false;
    }
    out.resize(static_cast<size_t>(size.QuadPart));
    DWORD read = 0;
    const BOOL ok = out.empty()
        ? TRUE
        : ReadFile(file, out.data(), static_cast<DWORD>(out.size()), &read, nullptr);
    CloseHandle(file);
    return ok && read == out.size();
}

static bool Sha256Hex(const unsigned char* data, size_t size, std::string& hexOut)
{
    BCRYPT_ALG_HANDLE alg = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    DWORD objectLen = 0;
    DWORD resultLen = 0;
    DWORD dataLen = 0;
    if (BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, nullptr, 0) != 0) return false;
    if (BCryptGetProperty(alg, BCRYPT_OBJECT_LENGTH, reinterpret_cast<PUCHAR>(&objectLen),
                          sizeof(objectLen), &dataLen, 0) != 0)
    {
        BCryptCloseAlgorithmProvider(alg, 0);
        return false;
    }
    std::vector<unsigned char> object(objectLen);
    unsigned char digest[32]{};
    bool ok = false;
    if (BCryptCreateHash(alg, &hash, object.data(), objectLen, nullptr, 0, 0) == 0
        && BCryptHashData(hash, const_cast<PUCHAR>(data), static_cast<ULONG>(size), 0) == 0
        && BCryptFinishHash(hash, digest, sizeof(digest), 0) == 0)
    {
        static const char* digits = "0123456789ABCDEF";
        hexOut.resize(64);
        for (size_t i = 0; i < sizeof(digest); ++i)
        {
            hexOut[i * 2] = digits[(digest[i] >> 4) & 0xF];
            hexOut[i * 2 + 1] = digits[digest[i] & 0xF];
        }
        ok = true;
    }
    if (hash) BCryptDestroyHash(hash);
    if (alg) BCryptCloseAlgorithmProvider(alg, 0);
    return ok;
}

static bool ExtractSha256ForFile(const std::string& json, const char* fileName, std::string& shaOut)
{
    const std::string key = std::string("\"") + fileName + "\"";
    size_t pos = json.find(key);
    if (pos == std::string::npos) return false;
    pos = json.find("\"sha256\"", pos);
    if (pos == std::string::npos) return false;
    pos = json.find(':', pos);
    if (pos == std::string::npos) return false;
    pos = json.find('"', pos + 1);
    if (pos == std::string::npos) return false;
    size_t end = json.find('"', pos + 1);
    if (end == std::string::npos || end <= pos + 1) return false;
    shaOut = json.substr(pos + 1, end - pos - 1);
    for (char& c : shaOut) c = static_cast<char>(toupper(static_cast<unsigned char>(c)));
    return shaOut.size() == 64;
}

static bool VerifyPayloadIntegrity()
{
    const std::wstring manifestPath = g_selfDir + L"engine.integrity.json";
    const std::wstring dllPath = g_selfDir + L"BetterRDP.SessionEngine.dll";
    const std::wstring iniPath = g_selfDir + L"BetterRDP.SessionEngine.ini";

    std::string manifest;
    if (!ReadIniFile(manifestPath, manifest))
    {
        WriteLog(L"engine.integrity.json missing beside DLL — refusing patches");
        return false;
    }

    std::string expectedDll;
    std::string expectedIni;
    if (!ExtractSha256ForFile(manifest, "BetterRDP.SessionEngine.dll", expectedDll)
        || !ExtractSha256ForFile(manifest, "BetterRDP.SessionEngine.ini", expectedIni))
    {
        WriteLog(L"engine.integrity.json missing required SHA-256 entries — refusing patches");
        return false;
    }

    std::vector<unsigned char> dllBytes;
    std::vector<unsigned char> iniBytes;
    if (!ReadFileBytes(dllPath, dllBytes) || !ReadFileBytes(iniPath, iniBytes))
    {
        WriteLog(L"Unable to read engine DLL/INI for integrity check — refusing patches");
        return false;
    }

    std::string actualDll;
    std::string actualIni;
    if (!Sha256Hex(dllBytes.data(), dllBytes.size(), actualDll)
        || !Sha256Hex(iniBytes.data(), iniBytes.size(), actualIni))
    {
        WriteLog(L"SHA-256 computation failed — refusing patches");
        return false;
    }

    if (_stricmp(actualDll.c_str(), expectedDll.c_str()) != 0
        || _stricmp(actualIni.c_str(), expectedIni.c_str()) != 0)
    {
        WriteLog(L"SHA-256 mismatch for DLL/INI vs engine.integrity.json — refusing patches");
        return false;
    }

    WriteLog(L"Payload integrity OK (DLL+INI SHA-256)");
    return true;
}

static bool IsRangeInImageSections(HMODULE module, unsigned long offset, size_t size)
{
    if (size == 0) return false;
    auto* base = reinterpret_cast<unsigned char*>(module);
    auto* dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return false;
    if (dos->e_lfanew <= 0) return false;
    auto* nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return false;

    const unsigned long long start = offset;
    const unsigned long long end = start + size;
    if (end < start) return false;

    auto* section = IMAGE_FIRST_SECTION(nt);
    for (WORD i = 0; i < nt->FileHeader.NumberOfSections; ++i)
    {
        const unsigned long long secStart = section[i].VirtualAddress;
        const unsigned long long secSize = section[i].Misc.VirtualSize
            ? section[i].Misc.VirtualSize
            : section[i].SizeOfRawData;
        const unsigned long long secEnd = secStart + secSize;
        if (start >= secStart && end <= secEnd)
        {
            return true;
        }
    }
    return false;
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

struct PlannedPatch
{
    const char* enableKey;
    unsigned long offset;
    std::vector<unsigned char> bytes;
    std::vector<unsigned char> expectedOld;
    bool hasOld;
};

static bool PlanPatch(HMODULE termsrv, const std::string& ini, const std::string& version,
                      const char* enableKey, const char* offsetKey, const char* codeKey,
                      const char* oldKey, PlannedPatch& out, bool& planned)
{
    planned = false;
    std::string enabled = IniGet(ini, version, enableKey);
    if (enabled != "1") return true; // skipped
    std::string offsetStr = IniGet(ini, version, offsetKey);
    std::string codeStr = codeKey ? IniGet(ini, version, codeKey) : std::string();
    if (offsetStr.empty())
    {
        WriteLog(Widen(std::string("Missing offset for ") + enableKey));
        return false;
    }

    unsigned long offset = ParseHex(offsetStr);
    auto* base = reinterpret_cast<unsigned char*>(termsrv);
    auto* target = base + offset;

    PlannedPatch patch{};
    patch.enableKey = enableKey;
    patch.offset = offset;
    patch.hasOld = false;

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
            if (!IsRangeInImageSections(termsrv, offset, expected.size()))
            {
                WriteLog(Widen(std::string("Old-bytes range outside image sections for ") + enableKey));
                return false;
            }
            if (memcmp(target, expected.data(), expected.size()) != 0)
            {
                WriteLog(Widen(std::string("Old-bytes mismatch for ") + enableKey
                               + " — refusing in-memory write (wrong build/offset)."));
                return false;
            }
            patch.expectedOld = std::move(expected);
            patch.hasOld = true;
        }
    }

    if (codeStr.empty())
    {
        WriteLog(Widen(std::string("Patch ") + enableKey + " offset=" + offsetStr + " has no code; skipped write"));
        return true;
    }

    auto bytes = ParseHexBytes(codeStr);
    if (bytes.empty())
    {
        WriteLog(Widen(std::string("Invalid patch code for ") + enableKey));
        return false;
    }
    if (!IsRangeInImageSections(termsrv, offset, bytes.size()))
    {
        WriteLog(Widen(std::string("Patch range outside image sections for ") + enableKey));
        return false;
    }

    patch.bytes = std::move(bytes);
    out = std::move(patch);
    planned = true;
    return true;
}

static bool ApplyIniPatches(HMODULE termsrv, const std::string& ini, const std::string& version)
{
    // Validate the full operation set before any write so a mid-set failure cannot leave
    // a partially patched termsrv image in memory.
    struct PatchSpec
    {
        const char* enableKey;
        const char* offsetKey;
        const char* codeKey;
        const char* oldKey;
    };
    const PatchSpec specs[] = {
        { "LocalOnlyPatch.x64", "LocalOnlyOffset.x64", "LocalOnlyCode.x64", "LocalOnlyOld.x64" },
        { "SingleUserPatch.x64", "SingleUserOffset.x64", "SingleUserCode.x64", "SingleUserOld.x64" },
        { "DefPolicyPatch.x64", "DefPolicyOffset.x64", "DefPolicyCode.x64", "DefPolicyOld.x64" },
    };

    std::vector<PlannedPatch> planned;
    for (const auto& spec : specs)
    {
        PlannedPatch patch{};
        bool include = false;
        if (!PlanPatch(termsrv, ini, version, spec.enableKey, spec.offsetKey, spec.codeKey, spec.oldKey, patch, include))
        {
            return false;
        }
        if (include)
        {
            planned.push_back(std::move(patch));
        }
    }

    std::string sl = IniGet(ini, version, "SLInitHook.x64");
    if (sl == "1")
    {
        WriteLog(L"SLInitHook.x64 requested — requires verified hook target; not applied in this build.");
    }

    auto* base = reinterpret_cast<unsigned char*>(termsrv);
    struct AppliedPatch
    {
        unsigned long offset;
        std::vector<unsigned char> original;
    };
    std::vector<AppliedPatch> applied;
    applied.reserve(planned.size());

    for (const auto& patch : planned)
    {
        if (patch.hasOld
            && memcmp(base + patch.offset, patch.expectedOld.data(), patch.expectedOld.size()) != 0)
        {
            WriteLog(Widen(std::string("Old-bytes changed before write for ") + patch.enableKey
                           + " — rolling back prior patches."));
            for (auto it = applied.rbegin(); it != applied.rend(); ++it)
            {
                WriteMemory(base + it->offset, it->original.data(), it->original.size());
            }
            return false;
        }

        AppliedPatch snapshot{};
        snapshot.offset = patch.offset;
        snapshot.original.assign(base + patch.offset, base + patch.offset + patch.bytes.size());
        if (!WriteMemory(base + patch.offset, patch.bytes.data(), patch.bytes.size()))
        {
            WriteLog(Widen(std::string("WriteMemory failed for ") + patch.enableKey
                           + " — rolling back prior patches."));
            for (auto it = applied.rbegin(); it != applied.rend(); ++it)
            {
                WriteMemory(base + it->offset, it->original.data(), it->original.size());
            }
            return false;
        }
        applied.push_back(std::move(snapshot));
    }
    return true;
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

    if (!VerifyPayloadIntegrity())
    {
        // Fail closed: keep TermService hosting stock termsrv without patches.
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
        // Fail closed on patch init: ServiceMain still forwards to stock termsrv (safe single-session).
        WriteLog(L"INI patch initialization aborted — forwarding ServiceMain without patches");
        return true;
    }

    WriteLog(L"Patches applied (RAM only)");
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
