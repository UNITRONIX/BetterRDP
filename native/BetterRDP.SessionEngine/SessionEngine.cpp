// BetterRDP.SessionEngine — TermService ServiceDll wrapper (x64).
// Architecture inspired by RDP Wrapper Library (Apache-2.0); see NOTICE.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <wintrust.h>
#include <softpub.h>
#include <mscat.h>
#include <bcrypt.h>
#include <string>
#include <vector>
#include <fstream>
#include <sstream>
#include <algorithm>
#include <cctype>
#include <cstdio>

#pragma comment(lib, "wintrust.lib")
#pragma comment(lib, "crypt32.lib")
#pragma comment(lib, "version.lib")
#pragma comment(lib, "bcrypt.lib")

typedef VOID (WINAPI *ServiceMain_t)(DWORD argc, LPTSTR* argv);
typedef VOID (WINAPI *SvchostPushServiceGlobals_t)(void*);

static HMODULE g_termsrv = nullptr;
static ServiceMain_t g_realServiceMain = nullptr;
static SvchostPushServiceGlobals_t g_pushGlobals = nullptr;
static std::wstring g_selfDir;
static bool g_initialized = false;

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

static std::wstring FallbackDirectory()
{
    wchar_t programData[MAX_PATH];
    DWORD len = GetEnvironmentVariableW(L"ProgramData", programData, MAX_PATH);
    std::wstring root;
    if (len > 0 && len < MAX_PATH)
    {
        root.assign(programData, len);
    }
    else
    {
        root = L"C:\\ProgramData";
    }
    while (!root.empty() && (root.back() == L'\\' || root.back() == L'/')) root.pop_back();
    return root + L"\\BetterRDP\\SessionEngine\\";
}

static bool AppendFileLine(const std::wstring& path, const std::wstring& line, DWORD* errorOut)
{
    HANDLE file = CreateFileW(path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, nullptr,
                              OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        if (errorOut) *errorOut = GetLastError();
        return false;
    }
    DWORD written = 0;
    BOOL ok = WriteFile(file, line.data(), (DWORD)(line.size() * sizeof(wchar_t)), &written, nullptr);
    DWORD err = ok ? 0 : GetLastError();
    CloseHandle(file);
    if (!ok && errorOut) *errorOut = err;
    return ok != FALSE;
}

static void WriteLog(const std::wstring& line)
{
    SYSTEMTIME st{};
    GetLocalTime(&st);
    wchar_t prefix[64];
    swprintf_s(prefix, L"%04u-%02u-%02u %02u:%02u:%02u ",
               st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond);
    std::wstring out = prefix + line + L"\r\n";

    DWORD error = 0;
    if (AppendFileLine(g_selfDir + L"BetterRDP.SessionEngine.log", out, &error))
    {
        return;
    }

    std::wstring fallback = FallbackDirectory();
    CreateDirectoryW(fallback.c_str(), nullptr);
    static bool fallbackNoted = false;
    if (!fallbackNoted)
    {
        fallbackNoted = true;
        std::wstring note = std::wstring(prefix) + L"Log fallback active: cannot write beside DLL in "
            + g_selfDir + L" (error " + std::to_wstring(error) + L")\r\n";
        AppendFileLine(fallback + L"BetterRDP.SessionEngine.log", note, nullptr);
    }
    AppendFileLine(fallback + L"BetterRDP.SessionEngine.log", out, nullptr);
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

static bool VerifyPayloadIntegrity(std::string& reasonOut)
{
    reasonOut.clear();
    const std::wstring manifestPath = g_selfDir + L"engine.integrity.json";
    const std::wstring dllPath = g_selfDir + L"BetterRDP.SessionEngine.dll";
    const std::wstring iniPath = g_selfDir + L"BetterRDP.SessionEngine.ini";

    std::string manifest;
    if (!ReadIniFile(manifestPath, manifest))
    {
        WriteLog(L"engine.integrity.json missing beside DLL — refusing patches");
        reasonOut = "integrity-manifest-missing";
        return false;
    }

    std::string expectedDll;
    std::string expectedIni;
    if (!ExtractSha256ForFile(manifest, "BetterRDP.SessionEngine.dll", expectedDll)
        || !ExtractSha256ForFile(manifest, "BetterRDP.SessionEngine.ini", expectedIni))
    {
        WriteLog(L"engine.integrity.json missing required SHA-256 entries — refusing patches");
        reasonOut = "integrity-manifest-invalid";
        return false;
    }

    std::vector<unsigned char> dllBytes;
    std::vector<unsigned char> iniBytes;
    if (!ReadFileBytes(dllPath, dllBytes) || !ReadFileBytes(iniPath, iniBytes))
    {
        WriteLog(L"Unable to read engine DLL/INI for integrity check — refusing patches");
        reasonOut = "integrity-read-failed";
        return false;
    }

    std::string actualDll;
    std::string actualIni;
    if (!Sha256Hex(dllBytes.data(), dllBytes.size(), actualDll)
        || !Sha256Hex(iniBytes.data(), iniBytes.size(), actualIni))
    {
        WriteLog(L"SHA-256 computation failed — refusing patches");
        reasonOut = "integrity-hash-failed";
        return false;
    }

    if (_stricmp(actualDll.c_str(), expectedDll.c_str()) != 0
        || _stricmp(actualIni.c_str(), expectedIni.c_str()) != 0)
    {
        WriteLog(L"SHA-256 mismatch for DLL/INI vs engine.integrity.json — refusing patches");
        reasonOut = "integrity-mismatch";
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
// NetworkService has no user certificate store. Catalog-signed OS binaries also
// return TRUST_E_NOSIGNATURE from WTD_CHOICE_FILE; the hash must be checked
// against a system catalog instead.
static const DWORD kTrustFlags =
    WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE | WTD_USE_LOCAL_MACHINE_CERTS;

static LONG WinVerifyEmbeddedFile(const std::wstring& path)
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
    data.dwStateAction = WTD_STATEACTION_IGNORE;
    data.dwProvFlags = kTrustFlags;
    return WinVerifyTrust(reinterpret_cast<HWND>(INVALID_HANDLE_VALUE), &action, &data);
}

static std::wstring HashToMemberTag(const BYTE* hash, DWORD len)
{
    static const wchar_t* hex = L"0123456789ABCDEF";
    std::wstring tag(static_cast<size_t>(len) * 2, L'0');
    for (DWORD i = 0; i < len; i++)
    {
        tag[static_cast<size_t>(i) * 2] = hex[hash[i] >> 4];
        tag[static_cast<size_t>(i) * 2 + 1] = hex[hash[i] & 0x0F];
    }
    return tag;
}

static LONG WinVerifyCatalogMember(
    HCATADMIN admin,
    const std::wstring& path,
    HANDLE file,
    const BYTE* hash,
    DWORD hashLen,
    const wchar_t* catalogPath,
    const std::wstring& memberTag)
{
    WINTRUST_CATALOG_INFO member{};
    member.cbStruct = sizeof(member);
    member.pcwszCatalogFilePath = catalogPath;
    member.pcwszMemberTag = memberTag.c_str();
    member.pcwszMemberFilePath = path.c_str();
    member.hMemberFile = file;
    member.pbCalculatedFileHash = const_cast<BYTE*>(hash);
    member.cbCalculatedFileHash = hashLen;
    member.hCatAdmin = admin;

    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    WINTRUST_DATA data{};
    data.cbStruct = sizeof(data);
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_NONE;
    data.dwUnionChoice = WTD_CHOICE_CATALOG;
    data.pCatalog = &member;
    data.dwStateAction = WTD_STATEACTION_IGNORE;
    data.dwProvFlags = kTrustFlags;
    return WinVerifyTrust(reinterpret_cast<HWND>(INVALID_HANDLE_VALUE), &action, &data);
}

// Accept a file whose hash is covered by a trusted catalog under CatRoot.
// A patched termsrv.dll no longer matches that hash, so it stays untrusted.
static bool VerifyViaSystemCatalog(const std::wstring& path, LONG* statusOut)
{
    HANDLE file = CreateFileW(
        path.c_str(),
        GENERIC_READ,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        nullptr,
        OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL,
        nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        *statusOut = static_cast<LONG>(GetLastError());
        return false;
    }

    const wchar_t* algorithms[] = { BCRYPT_SHA256_ALGORITHM, BCRYPT_SHA1_ALGORITHM };
    LONG last = TRUST_E_NOSIGNATURE;
    bool trusted = false;
    for (const wchar_t* algorithm : algorithms)
    {
        HCATADMIN admin = nullptr;
        if (!CryptCATAdminAcquireContext2(&admin, nullptr, algorithm, nullptr, 0))
        {
            last = static_cast<LONG>(GetLastError());
            continue;
        }

        DWORD hashLen = 0;
        if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, &hashLen, nullptr, 0) || hashLen == 0 || hashLen > 64)
        {
            last = static_cast<LONG>(GetLastError());
            CryptCATAdminReleaseContext(admin, 0);
            continue;
        }

        std::vector<BYTE> hash(hashLen);
        if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, &hashLen, hash.data(), 0))
        {
            last = static_cast<LONG>(GetLastError());
            CryptCATAdminReleaseContext(admin, 0);
            continue;
        }

        HCATINFO info = CryptCATAdminEnumCatalogFromHash(admin, hash.data(), hashLen, 0, nullptr);
        if (!info)
        {
            last = TRUST_E_NOSIGNATURE;
            CryptCATAdminReleaseContext(admin, 0);
            continue;
        }

        std::wstring memberTag = HashToMemberTag(hash.data(), hashLen);
        while (info)
        {
            CATALOG_INFO catalog{};
            catalog.cbStruct = sizeof(catalog);
            if (CryptCATCatalogInfoFromContext(info, &catalog, 0))
            {
                last = WinVerifyCatalogMember(admin, path, file, hash.data(), hashLen, catalog.wszCatalogFile, memberTag);
                if (last == ERROR_SUCCESS)
                {
                    trusted = true;
                }
            }

            HCATINFO next = trusted
                ? nullptr
                : CryptCATAdminEnumCatalogFromHash(admin, hash.data(), hashLen, 0, &info);
            CryptCATAdminReleaseCatalogContext(admin, info, 0);
            info = next;
            if (trusted)
            {
                break;
            }
        }

        CryptCATAdminReleaseContext(admin, 0);
        if (trusted)
        {
            break;
        }
    }

    CloseHandle(file);
    *statusOut = last;
    return trusted;
}

static bool VerifyTermsrvTrusted(const std::wstring& path)
{
    const LONG fileStatus = WinVerifyEmbeddedFile(path);
    if (fileStatus == ERROR_SUCCESS)
    {
        WriteLog(L"termsrv.dll Authenticode OK");
        return true;
    }

    LONG catalogStatus = TRUST_E_NOSIGNATURE;
    if (VerifyViaSystemCatalog(path, &catalogStatus))
    {
        wchar_t line[160];
        swprintf_s(line, L"termsrv.dll catalog signature OK (file WinVerifyTrust 0x%08X)", static_cast<unsigned>(fileStatus));
        WriteLog(line);
        return true;
    }

    wchar_t line[200];
    swprintf_s(
        line,
        L"termsrv.dll signature rejected — file 0x%08X catalog 0x%08X",
        static_cast<unsigned>(fileStatus),
        static_cast<unsigned>(catalogStatus));
    WriteLog(line);
    return false;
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

struct PatternByte
{
    bool wild;
    unsigned char value;
};

static bool ParsePattern(const std::string& text, std::vector<PatternByte>& out)
{
    out.clear();
    size_t i = 0;
    while (i < text.size())
    {
        while (i < text.size() && std::isspace(static_cast<unsigned char>(text[i]))) ++i;
        if (i >= text.size()) break;
        if (i + 1 < text.size() && text[i] == '?' && text[i + 1] == '?')
        {
            PatternByte byte{};
            byte.wild = true;
            byte.value = 0;
            out.push_back(byte);
            i += 2;
            continue;
        }
        if (i + 1 >= text.size() || !std::isxdigit(static_cast<unsigned char>(text[i]))
            || !std::isxdigit(static_cast<unsigned char>(text[i + 1])))
        {
            return false;
        }
        char buf[3] = { text[i], text[i + 1], 0 };
        PatternByte byte{};
        byte.wild = false;
        byte.value = static_cast<unsigned char>(strtoul(buf, nullptr, 16));
        out.push_back(byte);
        i += 2;
    }
    return !out.empty() && out.size() <= 64;
}

static bool ParseFileVersion(const std::string& text, unsigned parts[4])
{
    parts[0] = parts[1] = parts[2] = parts[3] = 0;
    unsigned a = 0, b = 0, c = 0, d = 0;
    int n = sscanf_s(text.c_str(), "%u.%u.%u.%u", &a, &b, &c, &d);
    if (n < 2) return false;
    parts[0] = a;
    parts[1] = b;
    parts[2] = c;
    parts[3] = d;
    return true;
}

static int CompareFileVersion(const unsigned left[4], const unsigned right[4])
{
    for (int i = 0; i < 4; ++i)
    {
        if (left[i] < right[i]) return -1;
        if (left[i] > right[i]) return 1;
    }
    return 0;
}

static bool VersionInRange(const std::string& version, const std::string& minText, const std::string& maxText)
{
    unsigned current[4], minParts[4], maxParts[4];
    if (!ParseFileVersion(version, current)
        || !ParseFileVersion(minText, minParts)
        || !ParseFileVersion(maxText, maxParts))
    {
        return false;
    }
    return CompareFileVersion(current, minParts) >= 0
        && CompareFileVersion(current, maxParts) <= 0;
}

static std::vector<std::string> ListSections(const std::string& text)
{
    std::vector<std::string> names;
    size_t pos = 0;
    while (pos < text.size())
    {
        size_t open = text.find('[', pos);
        if (open == std::string::npos) break;
        size_t close = text.find(']', open);
        if (close == std::string::npos) break;
        std::string name = text.substr(open + 1, close - open - 1);
        while (!name.empty() && (name.front() == ' ' || name.front() == '\t')) name.erase(name.begin());
        while (!name.empty() && (name.back() == ' ' || name.back() == '\t')) name.pop_back();
        if (!name.empty()) names.push_back(name);
        pos = close + 1;
    }
    return names;
}

// Returns the number of hits in executable sections. When the count is 1, rvaOut is that site.
static int FindUniqueExecutableMatch(HMODULE module, const std::vector<PatternByte>& pattern, unsigned long& rvaOut)
{
    if (pattern.empty()) return 0;
    auto* base = reinterpret_cast<unsigned char*>(module);
    auto* dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE || dos->e_lfanew <= 0) return 0;
    auto* nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return 0;

    int hits = 0;
    auto* section = IMAGE_FIRST_SECTION(nt);
    for (WORD i = 0; i < nt->FileHeader.NumberOfSections; ++i)
    {
        if ((section[i].Characteristics & IMAGE_SCN_MEM_EXECUTE) == 0) continue;
        const unsigned long size = section[i].Misc.VirtualSize
            ? section[i].Misc.VirtualSize
            : section[i].SizeOfRawData;
        if (size < pattern.size()) continue;
        const unsigned char* start = base + section[i].VirtualAddress;
        const unsigned long last = size - static_cast<unsigned long>(pattern.size());
        for (unsigned long offset = 0; offset <= last; ++offset)
        {
            bool match = true;
            for (size_t j = 0; j < pattern.size(); ++j)
            {
                if (!pattern[j].wild && start[offset + j] != pattern[j].value)
                {
                    match = false;
                    break;
                }
            }
            if (!match) continue;
            ++hits;
            if (hits == 1)
            {
                rvaOut = section[i].VirtualAddress + offset;
            }
            if (hits > 1) return hits;
        }
    }
    return hits;
}

static std::string SanitizeReason(const std::string& reason)
{
    std::string out;
    for (char c : reason)
    {
        if (c == '\r' || c == '\n') continue;
        out.push_back(c);
    }
    return out;
}

static bool WriteApplyFile(const std::wstring& path, const std::string& body)
{
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, FILE_SHARE_READ, nullptr,
                              CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    DWORD written = 0;
    BOOL ok = WriteFile(file, body.data(), static_cast<DWORD>(body.size()), &written, nullptr);
    CloseHandle(file);
    return ok != FALSE;
}

static void WriteApplyResult(const std::string& version, bool applied, const std::string& source,
                             const std::string& reason)
{
    std::string body = std::string("result=") + (applied ? "applied" : "forward-only")
        + "\r\nversion=" + version
        + "\r\nsource=" + source
        + "\r\nreason=" + SanitizeReason(reason) + "\r\n";
    if (WriteApplyFile(g_selfDir + L"BetterRDP.SessionEngine.apply", body))
    {
        return;
    }

    std::wstring fallback = FallbackDirectory();
    CreateDirectoryW(fallback.c_str(), nullptr);
    WriteApplyFile(fallback + L"BetterRDP.SessionEngine.apply", body);
}

static bool ResolveKey(HMODULE termsrv, const std::string& ini, const std::string& section,
                       const char* enableKey, const char* offsetKey, const char* codeKey,
                       const char* oldKey, const char* patternKey, PlannedPatch& out, bool& planned)
{
    planned = false;
    if (IniGet(ini, section, enableKey) != "1") return true;

    std::string patternText = IniGet(ini, section, patternKey);
    if (!patternText.empty())
    {
        std::vector<PatternByte> pattern;
        if (!ParsePattern(patternText, pattern))
        {
            WriteLog(Widen(std::string("Invalid pattern for ") + enableKey + " in [" + section + "]"));
            return true;
        }
        unsigned long rva = 0;
        const int hits = FindUniqueExecutableMatch(termsrv, pattern, rva);
        if (hits != 1)
        {
            WriteLog(Widen(std::string("Pattern for ") + enableKey + " in [" + section + "] hits="
                           + std::to_string(hits) + " — skipped"));
            return true;
        }
        char rvaText[32];
        sprintf_s(rvaText, "0x%lX", rva);
        WriteLog(Widen(std::string("Pattern for ") + enableKey + " in [" + section + "] hits=1 at rva="
                       + rvaText));
        std::string codeStr = IniGet(ini, section, codeKey);
        auto bytes = ParseHexBytes(codeStr);
        if (bytes.empty() || bytes.size() > pattern.size())
        {
            WriteLog(Widen(std::string("Invalid patch code for ") + enableKey));
            return true;
        }
        if (!IsRangeInImageSections(termsrv, rva, bytes.size()))
        {
            WriteLog(Widen(std::string("Pattern site outside image sections for ") + enableKey));
            return true;
        }
        auto* target = reinterpret_cast<unsigned char*>(termsrv) + rva;
        std::string oldStr = IniGet(ini, section, oldKey);
        std::vector<unsigned char> expected;
        if (!oldStr.empty())
        {
            expected = ParseHexBytes(oldStr);
            if (expected.empty() || expected.size() > pattern.size()
                || memcmp(target, expected.data(), expected.size()) != 0)
            {
                WriteLog(Widen(std::string("Old-bytes mismatch for signature ") + enableKey
                               + " in [" + section + "]"));
                return true;
            }
        }
        PlannedPatch patch{};
        patch.enableKey = enableKey;
        patch.offset = rva;
        patch.bytes = std::move(bytes);
        patch.expectedOld = std::move(expected);
        patch.hasOld = !patch.expectedOld.empty();
        out = std::move(patch);
        planned = true;
        return true;
    }

    return PlanPatch(termsrv, ini, section, enableKey, offsetKey, codeKey, oldKey, out, planned);
}

static bool ApplyIniPatches(HMODULE termsrv, const std::string& ini, const std::string& version,
                            std::string& sourceOut, std::string& reasonOut)
{
    sourceOut.clear();
    reasonOut.clear();
    struct PatchSpec
    {
        const char* enableKey;
        const char* offsetKey;
        const char* codeKey;
        const char* oldKey;
        const char* patternKey;
    };
    const PatchSpec specs[] = {
        { "LocalOnlyPatch.x64", "LocalOnlyOffset.x64", "LocalOnlyCode.x64", "LocalOnlyOld.x64", "LocalOnlyPattern.x64" },
        { "SingleUserPatch.x64", "SingleUserOffset.x64", "SingleUserCode.x64", "SingleUserOld.x64", "SingleUserPattern.x64" },
        { "DefPolicyPatch.x64", "DefPolicyOffset.x64", "DefPolicyCode.x64", "DefPolicyOld.x64", "DefPolicyPattern.x64" },
    };

    const auto sections = ListSections(ini);
    std::vector<std::string> families;
    for (const auto& name : sections)
    {
        if (name.size() >= 6 && _strnicmp(name.c_str(), "Patch.", 6) == 0)
        {
            if (VersionInRange(version, IniGet(ini, name, "MinFileVersion"), IniGet(ini, name, "MaxFileVersion")))
            {
                families.push_back(name);
            }
        }
    }

    std::vector<PlannedPatch> planned;
    std::string source;
    for (const auto& spec : specs)
    {
        PlannedPatch patch{};
        bool include = false;
        std::string chosen;
        bool exactEnabled = IniGet(ini, version, spec.enableKey) == "1";
        if (exactEnabled)
        {
            // A rejected exact offset falls through to a signature family instead of
            // leaving every other key unpatched.
            if (!ResolveKey(termsrv, ini, version, spec.enableKey, spec.offsetKey, spec.codeKey,
                            spec.oldKey, spec.patternKey, patch, include))
            {
                include = false;
            }
            if (include) chosen = version;
        }
        if (!include)
        {
            for (const auto& family : families)
            {
                PlannedPatch familyPatch{};
                bool familyInclude = false;
                if (!ResolveKey(termsrv, ini, family, spec.enableKey, spec.offsetKey, spec.codeKey,
                                spec.oldKey, spec.patternKey, familyPatch, familyInclude))
                {
                    reasonOut = "invalid-patch-spec";
                    return false;
                }
                if (familyInclude)
                {
                    patch = std::move(familyPatch);
                    include = true;
                    chosen = family;
                    break;
                }
            }
        }
        if (!include) continue;
        planned.push_back(std::move(patch));
        if (!source.empty()) source += "+";
        source += chosen;
    }

    std::string sl = IniGet(ini, version, "SLInitHook.x64");
    if (sl == "1")
    {
        WriteLog(L"SLInitHook.x64 requested — requires verified hook target; not applied in this build.");
    }

    if (planned.empty())
    {
        WriteLog(Widen("No verified patch for " + version));
        reasonOut = "no-verified-patch";
        return true;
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
            reasonOut = "old-bytes-changed";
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
            reasonOut = "patch-write-failed";
            return false;
        }
        applied.push_back(std::move(snapshot));
    }

    sourceOut = source;
    return true;
}

static bool InitializeEngine(HMODULE self)
{
    if (g_initialized)
    {
        return g_realServiceMain != nullptr;
    }
    g_initialized = true;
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
        WriteApplyResult({}, false, {}, "termsrv-load-failed");
        return false;
    }

    g_realServiceMain = (ServiceMain_t)GetProcAddress(g_termsrv, "ServiceMain");
    g_pushGlobals = (SvchostPushServiceGlobals_t)GetProcAddress(g_termsrv, "SvchostPushServiceGlobals");
    if (!g_realServiceMain)
    {
        WriteLog(L"GetProcAddress ServiceMain failed");
        WriteApplyResult({}, false, {}, "servicemain-missing");
        return false;
    }
    if (!g_pushGlobals)
    {
        WriteLog(L"GetProcAddress SvchostPushServiceGlobals failed");
    }

    std::string version = GetTermsrvFileVersion();
    WriteLog(Widen("termsrv FileVersion=" + version));

    if (!termsrvTrusted)
    {
        // Still host TermService, but refuse accidental patching of a modified/untrusted binary.
        WriteLog(L"Refusing in-memory patches: termsrv.dll is not a trusted system binary");
        WriteApplyResult(version, false, {}, "termsrv-untrusted");
        return true;
    }

    std::wstring iniPath = g_selfDir + L"BetterRDP.SessionEngine.ini";
    std::string ini;
    if (!ReadIniFile(iniPath, ini))
    {
        WriteLog(L"INI not found beside DLL — forwarding ServiceMain without patches");
        WriteApplyResult(version, false, {}, "ini-missing");
        return true;
    }

    std::string integrityReason;
    if (!VerifyPayloadIntegrity(integrityReason))
    {
        // Fail closed: keep TermService hosting stock termsrv without patches.
        WriteApplyResult(version, false, {}, integrityReason);
        return true;
    }

    std::string source;
    std::string patchReason;
    if (!ApplyIniPatches(g_termsrv, ini, version, source, patchReason))
    {
        // Fail closed on patch init: ServiceMain still forwards to stock termsrv (safe single-session).
        WriteLog(L"INI patch initialization aborted — forwarding ServiceMain without patches");
        WriteApplyResult(version, false, {}, patchReason.empty() ? "ini-aborted" : patchReason);
        return true;
    }

    if (source.empty())
    {
        WriteApplyResult(version, false, {}, patchReason.empty() ? "no-verified-patch" : patchReason);
        return true;
    }

    WriteLog(Widen("Patches applied (RAM only) source=" + source));
    WriteApplyResult(version, true, source, {});
    return true;
}

extern "C" __declspec(dllexport) VOID WINAPI SvchostPushServiceGlobals(void* globals)
{
    HMODULE self = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                       (LPCWSTR)&SvchostPushServiceGlobals, &self);
    InitializeEngine(self);
    if (g_pushGlobals)
    {
        g_pushGlobals(globals);
    }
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
    if (g_realServiceMain)
    {
        g_realServiceMain(argc, argv);
    }
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        // Do NOT InitializeEngine / LoadLibrary(termsrv) here — DllMain holds the
        // loader lock and hangs TermService (svchost) on ServiceDll attach.
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}
