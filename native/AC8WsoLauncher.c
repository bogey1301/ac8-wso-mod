// ACE COMBAT 8 WSO Companion 無コンソール起動ヘルパー (AC8WsoLauncher.dll)
// 役割:
//   UE4SS Lua から package.loadlib() 経由で呼び出され、os.execute() / cmd.exe を
//   一切経由せずに runtime ディレクトリ作成および AC8WsoCompanion.exe の起動を行う。
// 特徴:
//   - lua_State* 引数には一切触れないため、Lua のバージョンやリンク方式を問わず安全。
//   - 戻り値は常に 0（Lua 側へ返す値 0 個）。
//   - 依存 DLL は kernel32.dll のみ（VC++ ランタイム・windows.h すら不要）。

#include <stdint.h>
#include <stddef.h>

typedef int BOOL;
typedef unsigned long DWORD;
typedef unsigned short WORD;
typedef unsigned char BYTE;
typedef void* HANDLE;
typedef void* HMODULE;
typedef void* HINSTANCE;
typedef void* LPVOID;
typedef wchar_t WCHAR;

#define TRUE 1
#define FALSE 0
#define NULL ((void*)0)
#define DLL_PROCESS_ATTACH 1
#define MAX_PATH_BUF 520
#define MAX_CMD_BUF 1080
#define INVALID_FILE_ATTRIBUTES ((DWORD)0xFFFFFFFFu)
#define FILE_ATTRIBUTE_DIRECTORY ((DWORD)0x00000010u)
#define STARTF_USESHOWWINDOW ((DWORD)0x00000001u)
#define SW_HIDE 0
#define CREATE_NEW_PROCESS_GROUP ((DWORD)0x00000200u)
#define CREATE_NO_WINDOW ((DWORD)0x08000000u)

typedef struct _STARTUPINFOW {
    DWORD cb;
    WCHAR* lpReserved;
    WCHAR* lpDesktop;
    WCHAR* lpTitle;
    DWORD dwX;
    DWORD dwY;
    DWORD dwXSize;
    DWORD dwYSize;
    DWORD dwXCountChars;
    DWORD dwYCountChars;
    DWORD dwFillAttribute;
    DWORD dwFlags;
    WORD wShowWindow;
    WORD cbReserved2;
    BYTE* lpReserved2;
    HANDLE hStdInput;
    HANDLE hStdOutput;
    HANDLE hStdError;
} STARTUPINFOW;

typedef struct _PROCESS_INFORMATION {
    HANDLE hProcess;
    HANDLE hThread;
    DWORD dwProcessId;
    DWORD dwThreadId;
} PROCESS_INFORMATION;

__declspec(dllimport) BOOL __stdcall DisableThreadLibraryCalls(HMODULE hLibModule);
__declspec(dllimport) DWORD __stdcall GetModuleFileNameW(HMODULE hModule, WCHAR* lpFilename, DWORD nSize);
__declspec(dllimport) BOOL __stdcall CreateDirectoryW(const WCHAR* lpPathName, LPVOID lpSecurityAttributes);
__declspec(dllimport) DWORD __stdcall GetFileAttributesW(const WCHAR* lpFileName);
__declspec(dllimport) BOOL __stdcall CreateProcessW(
    const WCHAR* lpApplicationName,
    WCHAR* lpCommandLine,
    LPVOID lpProcessAttributes,
    LPVOID lpThreadAttributes,
    BOOL bInheritHandles,
    DWORD dwCreationFlags,
    LPVOID lpEnvironment,
    const WCHAR* lpCurrentDirectory,
    STARTUPINFOW* lpStartupInfo,
    PROCESS_INFORMATION* lpProcessInformation);
__declspec(dllimport) BOOL __stdcall CloseHandle(HANDLE hObject);

static HMODULE g_module = NULL;

static size_t wlen(const WCHAR* s)
{
    size_t n = 0;
    while (s && s[n] != L'\0') n++;
    return n;
}

static BOOL get_module_dir(WCHAR* out_dir, DWORD cap)
{
    if (!g_module || !out_dir || cap < 4) return FALSE;
    DWORD len = GetModuleFileNameW(g_module, out_dir, cap);
    if (len == 0 || len >= cap) return FALSE;

    while (len > 0 && out_dir[len - 1] != L'\\' && out_dir[len - 1] != L'/')
    {
        len--;
    }
    if (len == 0) return FALSE;
    if (len > 3) len--;
    out_dir[len] = L'\0';
    return TRUE;
}

static BOOL join_path(WCHAR* dst, size_t cap, const WCHAR* base_dir, const WCHAR* suffix)
{
    size_t a = wlen(base_dir);
    size_t b = wlen(suffix);
    if (a + b + 1 > cap) return FALSE;
    for (size_t i = 0; i < a; i++) dst[i] = base_dir[i];
    for (size_t i = 0; i < b; i++) dst[a + i] = suffix[i];
    dst[a + b] = L'\0';
    return TRUE;
}

static BOOL get_parent_dir(const WCHAR* path, WCHAR* out_dir, size_t cap)
{
    size_t len = wlen(path);
    if (len == 0 || len >= cap) return FALSE;
    while (len > 0 && (path[len - 1] == L'\\' || path[len - 1] == L'/'))
    {
        len--;
    }
    while (len > 0 && path[len - 1] != L'\\' && path[len - 1] != L'/')
    {
        len--;
    }
    if (len == 0) return FALSE;
    if (len > 3) len--;
    if (len + 1 > cap) return FALSE;
    for (size_t i = 0; i < len; i++) out_dir[i] = path[i];
    out_dir[len] = L'\0';
    return TRUE;
}

static BOOL file_exists(const WCHAR* path)
{
    DWORD attr = GetFileAttributesW(path);
    return attr != INVALID_FILE_ATTRIBUTES && (attr & FILE_ATTRIBUTE_DIRECTORY) == 0;
}

static BOOL has_config_in(const WCHAR* dir)
{
    WCHAR cfg_buf[MAX_PATH_BUF];
    if (!join_path(cfg_buf, MAX_PATH_BUF, dir, L"\\config\\app.json")) return FALSE;
    return file_exists(cfg_buf);
}

static BOOL append_str(WCHAR* dst, size_t cap, size_t* pos, const WCHAR* src)
{
    size_t slen = wlen(src);
    if (*pos + slen + 1 > cap) return FALSE;
    for (size_t i = 0; i < slen; i++) dst[*pos + i] = src[i];
    *pos += slen;
    dst[*pos] = L'\0';
    return TRUE;
}

static BOOL resolve_data_companion_dir(const WCHAR* dll_dir, WCHAR* out_dir, size_t cap, BOOL* out_is_same_dir)
{
    // 1. 同一フォルダ統合配置（従来の手動展開互換）
    if (has_config_in(dll_dir))
    {
        size_t pos = 0;
        if (!append_str(out_dir, cap, &pos, dll_dir)) return FALSE;
        if (out_is_same_dir) *out_is_same_dir = TRUE;
        return TRUE;
    }

    // 2. ACE8 Mod Launcher 2 ファイル分離配置:
    //    ...\Mods\AC8WsoModCompanion\companion -> ...\Mods\<DataMod>\companion
    WCHAR mod_dir[MAX_PATH_BUF];
    WCHAR mods_dir[MAX_PATH_BUF];
    if (!get_parent_dir(dll_dir, mod_dir, MAX_PATH_BUF)) return FALSE;
    if (!get_parent_dir(mod_dir, mods_dir, MAX_PATH_BUF)) return FALSE;

    if (join_path(out_dir, cap, mods_dir, L"\\AC8WsoModCore\\companion") && has_config_in(out_dir))
    {
        if (out_is_same_dir) *out_is_same_dir = FALSE;
        return TRUE;
    }
    return FALSE;
}

static void ensure_dirs_in(const WCHAR* base_dir)
{
    WCHAR path_buf[MAX_PATH_BUF];
    if (join_path(path_buf, MAX_PATH_BUF, base_dir, L"\\runtime"))
    {
        CreateDirectoryW(path_buf, NULL);
    }
    if (join_path(path_buf, MAX_PATH_BUF, base_dir, L"\\runtime\\probes"))
    {
        CreateDirectoryW(path_buf, NULL);
    }
}

BOOL __stdcall _DllMainCRTStartup(HINSTANCE hinst, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = hinst;
        DisableThreadLibraryCalls(hinst);
    }
    return TRUE;
}

// Lua C 関数: Data 側 companion ディレクトリに runtime ディレクトリを作成するだけ（auto_launch_companion = false 時用）
__declspec(dllexport) int __cdecl ensure_runtime_dirs(void* lua_state_unused)
{
    (void)lua_state_unused;
    WCHAR dll_dir[MAX_PATH_BUF];
    WCHAR data_dir[MAX_PATH_BUF];
    if (get_module_dir(dll_dir, MAX_PATH_BUF) &&
        resolve_data_companion_dir(dll_dir, data_dir, MAX_PATH_BUF, NULL))
    {
        ensure_dirs_in(data_dir);
    }
    return 0;
}

// Lua C 関数: runtime ディレクトリを作成し、AC8WsoCompanion.exe を非表示で起動
// （同一フォルダ統合配置と ACE8 Mod Launcher 分離配置の両方に対応）
__declspec(dllexport) int __cdecl launch_companion(void* lua_state_unused)
{
    (void)lua_state_unused;
    WCHAR dll_dir[MAX_PATH_BUF];
    WCHAR data_dir[MAX_PATH_BUF];
    WCHAR exe_path[MAX_PATH_BUF];
    WCHAR cmd_line[MAX_CMD_BUF];
    BOOL is_same_dir = TRUE;

    if (!get_module_dir(dll_dir, MAX_PATH_BUF)) return 0;
    if (!resolve_data_companion_dir(dll_dir, data_dir, MAX_PATH_BUF, &is_same_dir)) return 0;
    ensure_dirs_in(data_dir);

    if (!join_path(exe_path, MAX_PATH_BUF, dll_dir, L"\\AC8WsoCompanion.exe")) return 0;
    if (!file_exists(exe_path)) return 0;

    size_t pos = 0;
    cmd_line[0] = L'\0';
    if (!append_str(cmd_line, MAX_CMD_BUF, &pos, L"\"")) return 0;
    if (!append_str(cmd_line, MAX_CMD_BUF, &pos, exe_path)) return 0;
    if (!append_str(cmd_line, MAX_CMD_BUF, &pos, L"\"")) return 0;
    if (!is_same_dir)
    {
        if (!append_str(cmd_line, MAX_CMD_BUF, &pos, L" --base-dir \"")) return 0;
        if (!append_str(cmd_line, MAX_CMD_BUF, &pos, data_dir)) return 0;
        if (!append_str(cmd_line, MAX_CMD_BUF, &pos, L"\"")) return 0;
    }

    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    for (size_t i = 0; i < sizeof(si); i++) ((unsigned char*)&si)[i] = 0;
    for (size_t i = 0; i < sizeof(pi); i++) ((unsigned char*)&pi)[i] = 0;
    si.cb = (DWORD)sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;

    DWORD flags = CREATE_NO_WINDOW | CREATE_NEW_PROCESS_GROUP;
    BOOL ok = CreateProcessW(
        exe_path,
        cmd_line,
        NULL,
        NULL,
        FALSE,
        flags,
        NULL,
        data_dir,
        &si,
        &pi);
    if (ok)
    {
        if (pi.hThread) CloseHandle(pi.hThread);
        if (pi.hProcess) CloseHandle(pi.hProcess);
    }
    return 0;
}
