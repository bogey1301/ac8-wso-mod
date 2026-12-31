// ACE COMBAT 8 WSO Companion 無コンソール起動ヘルパー (AC8WsoLauncher.dll)
// 役割:
//   UE4SS Lua から package.loadlib() 経由で呼び出され、os.execute() / cmd.exe を
//   一切経由せずに runtime ディレクトリ作成および AC8WsoCompanion.exe の起動を行う。
// 特徴:
//   - lua_State* 引数には一切触れないため、Lua のバージョンやリンク方式を問わず安全。
//   - 戻り値は常に 0（Lua 側へ返す値 0 個）。
//   - 標準 CRT 静的リンク (/MT) のため VC++ 再頒布可能パッケージ不要。

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <wchar.h>
#include <string.h>

#define MAX_PATH_BUF 520
#define MAX_CMD_BUF 1080

static HMODULE g_module = NULL;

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
    size_t a = wcslen(base_dir);
    size_t b = wcslen(suffix);
    if (a + b + 1 > cap) return FALSE;
    memcpy(dst, base_dir, a * sizeof(WCHAR));
    memcpy(dst + a, suffix, b * sizeof(WCHAR));
    dst[a + b] = L'\0';
    return TRUE;
}

static BOOL get_parent_dir(const WCHAR* path, WCHAR* out_dir, size_t cap)
{
    size_t len = wcslen(path);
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
    memcpy(out_dir, path, len * sizeof(WCHAR));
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
    size_t slen = wcslen(src);
    if (*pos + slen + 1 > cap) return FALSE;
    memcpy(dst + *pos, src, slen * sizeof(WCHAR));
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

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID lpReserved)
{
    (void)lpReserved;
    if (ul_reason_for_call == DLL_PROCESS_ATTACH)
    {
        g_module = hModule;
        DisableThreadLibraryCalls(hModule);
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
    memset(&si, 0, sizeof(si));
    memset(&pi, 0, sizeof(pi));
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
