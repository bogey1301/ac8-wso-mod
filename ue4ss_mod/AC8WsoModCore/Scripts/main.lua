-- AC8 WSO Mod Core (Lua, config, voice & subtitle assets) - requires AC8WsoModCompanion
-- シングルプレイ / オフライン専用
-- 役割:
--   1. 現在の搭乗機クラス名 (例: BP_PlayerPlane_PPxxxx_<code>_C) を検出して外部アプリへ送信
--   2. config.lua の候補フィールドを安全に読み取り、状態遷移イベントを JSONL へ高速出力
--   3. F8 キーで Pawn / PlayerController / HUD のクラス・プロパティ・関数をダンプ
--   4. F9 キーで missile_alert のテストイベントを送信

local MOD_NAME = "[AC8WsoModCore]"
local config = require("config")

local UEHelpers = nil
pcall(function()
    UEHelpers = require("UEHelpers")
end)

local function log(msg)
    if config.debug_log then
        print(string.format("%s %s\n", MOD_NAME, tostring(msg)))
    end
end

-- この MOD (AC8WsoModCore) のルートディレクトリを動的に解決（ACE8 Mod Launcher / 配布対応）
local function file_exists(path)
    if type(path) ~= "string" or path == "" then return false end
    local f = io.open(path, "rb")
    if f then
        f:close()
        return true
    end
    return false
end

local function dir_of_scripts_file(src)
    if type(src) ~= "string" or src == "" then return nil end
    if src:sub(1, 1) == "@" then
        src = src:sub(2)
    end
    src = src:gsub("/", "\\")
    local scripts_dir = src:match("^(.*)\\[^\\]+$")
    if not scripts_dir then return nil end
    local mod_dir = scripts_dir:match("^(.*)\\[^\\]+$")
    if mod_dir and mod_dir ~= "" then
        return mod_dir
    end
    return nil
end

local function is_absolute_win_path(p)
    if type(p) ~= "string" then return false end
    return p:match("^[A-Za-z]:\\") ~= nil or p:match("^\\\\") ~= nil
end

local function parent_dir(path)
    if type(path) ~= "string" or path == "" then return nil end
    local norm = path:gsub("/", "\\"):gsub("\\+$", "")
    local p = norm:match("^(.*)\\[^\\]+$")
    if p and p ~= "" then
        return p
    end
    return nil
end

local function get_data_mod_dir()
    local candidates = {}

    -- ① debug.getinfo から取得
    if debug and debug.getinfo then
        local ok, info = pcall(debug.getinfo, 1, "S")
        local src = ok and info and info.source or ""
        local d = dir_of_scripts_file(src)
        if d then candidates[#candidates + 1] = d end
    end

    -- ② package.searchpath("config", package.path) から取得（UE4SS で最も確実）
    if package and package.searchpath and package.path then
        local ok, found = pcall(package.searchpath, "config", package.path)
        if ok and type(found) == "string" then
            local d = dir_of_scripts_file(found)
            if d then candidates[#candidates + 1] = d end
        end
    end

    -- ③ package.path 内の AC8WsoModCore\Scripts エントリから取得
    if package and package.path then
        for entry in package.path:gmatch("[^;]+") do
            local norm = entry:gsub("/", "\\")
            local low = norm:lower()
            if low:find("ac8wsomodcore\\scripts", 1, true) then
                local d = dir_of_scripts_file(norm)
                if d then candidates[#candidates + 1] = d end
            end
        end
    end

    -- ④ カレントディレクトリ (Game\Binaries\Win64) からの相対パスを直接確認（io.popen は使わない）
    candidates[#candidates + 1] = "ue4ss\\Mods\\AC8WsoModCore"
    candidates[#candidates + 1] = "Mods\\AC8WsoModCore"

    -- companion\config\app.json が実在する絶対パスを最優先採用
    for _, d in ipairs(candidates) do
        if is_absolute_win_path(d) and file_exists(d .. "\\companion\\config\\app.json") then
            return d
        end
    end
    for _, d in ipairs(candidates) do
        if file_exists(d .. "\\companion\\config\\app.json") then
            return d
        end
    end
    -- 開発時フォールバック: AC8WsoCompanion.exe が存在するフォルダを採用
    for _, d in ipairs(candidates) do
        if is_absolute_win_path(d) and file_exists(d .. "\\companion\\AC8WsoCompanion.exe") then
            return d
        end
    end
    for _, d in ipairs(candidates) do
        if file_exists(d .. "\\companion\\AC8WsoCompanion.exe") then
            return d
        end
    end
    log("警告: AC8WsoModCore のルートディレクトリが見つかりません (候補数=" .. tostring(#candidates) .. ")")
    return nil
end

local function find_companion_bin_dir(data_mod_dir)
    local candidates = {}

    -- ① 同一フォルダ配置（開発時・手動統合配置）
    if data_mod_dir then
        candidates[#candidates + 1] = data_mod_dir .. "\\companion"

        -- ② ACE8 Mod Launcher 2 ファイル分離配置（兄弟 MOD フォルダ）
        local mods_dir = parent_dir(data_mod_dir)
        if mods_dir then
            candidates[#candidates + 1] = mods_dir .. "\\AC8WsoModCompanion\\companion"
        end
    end

    -- ③ カレントディレクトリからの相対パスフォールバック
    candidates[#candidates + 1] = "ue4ss\\Mods\\AC8WsoModCompanion\\companion"
    candidates[#candidates + 1] = "Mods\\AC8WsoModCompanion\\companion"
    candidates[#candidates + 1] = "ue4ss\\Mods\\AC8WsoModCore\\companion"
    candidates[#candidates + 1] = "Mods\\AC8WsoModCore\\companion"

    for _, d in ipairs(candidates) do
        if is_absolute_win_path(d) and file_exists(d .. "\\AC8WsoCompanion.exe") then
            return d
        end
    end
    for _, d in ipairs(candidates) do
        if file_exists(d .. "\\AC8WsoCompanion.exe") then
            return d
        end
    end
    log("警告: AC8WsoCompanion.exe が見つかりません (候補数=" .. tostring(#candidates) .. ")")
    return nil
end

local companion_exe_path = nil
local launcher_dll_path = nil
local function call_launcher_export(func_name)
    if not launcher_dll_path or not file_exists(launcher_dll_path) then
        return false, "AC8WsoLauncher.dll not found"
    end
    if not (package and package.loadlib) then
        return false, "package.loadlib unavailable"
    end
    local fn, load_err = package.loadlib(launcher_dll_path, func_name)
    if not fn then
        return false, tostring(load_err)
    end
    local ok, call_err = pcall(fn)
    if not ok then
        return false, tostring(call_err)
    end
    return true, nil
end

local function setup_portable_companion()
    local data_mod_dir = get_data_mod_dir()
    if not data_mod_dir then return end

    local bin_dir = find_companion_bin_dir(data_mod_dir)
    if not bin_dir then return end

    local exe_path = bin_dir .. "\\AC8WsoCompanion.exe"
    if not file_exists(exe_path) then return end

    local runtime_dir = data_mod_dir .. "\\companion\\runtime"
    local probes_dir = runtime_dir .. "\\probes"
    config.event_file_path = runtime_dir .. "\\events.jsonl"
    config.probe_dump_path = runtime_dir .. "\\probe_dump.txt"
    config.probe_archive_dir = probes_dir
    companion_exe_path = exe_path
    launcher_dll_path = bin_dir .. "\\AC8WsoLauncher.dll"

    -- cmd.exe を出さずに runtime ディレクトリを事前作成
    if config.auto_launch_companion == false then
        call_launcher_export("ensure_runtime_dirs")
    end
    log("ポータブル構成を検出: exe=" .. exe_path .. " / data=" .. data_mod_dir .. "\\companion")
end

local function launch_companion_if_configured()
    if not companion_exe_path or config.auto_launch_companion == false then
        return
    end
    -- AC8WsoLauncher.dll 経由で CreateProcessW(CREATE_NO_WINDOW) を直接呼び出し、
    -- コマンドプロンプトのウィンドウ表示やフォーカス奪取を完全に防ぐ
    local ok, err = call_launcher_export("launch_companion")
    if ok then
        log("コンパニオンアプリを無コンソール起動しました: " .. companion_exe_path)
    else
        log("コンパニオンアプリ起動に失敗 (os.execute フォールバックはフォーカス奪取防止のため無効): " .. tostring(err))
    end
end

-- JSON 文字列エスケープ（外部依存ゼロ）
local function json_escape(s)
    s = tostring(s)
    s = s:gsub("\\", "\\\\")
    s = s:gsub('"', '\\"')
    s = s:gsub("\r", "\\r")
    s = s:gsub("\n", "\\n")
    s = s:gsub("\t", "\\t")
    return s
end

local function json_encode_value(v)
    local t = type(v)
    if t == "string" then
        return '"' .. json_escape(v) .. '"'
    elseif t == "number" then
        if v ~= v or v == math.huge or v == -math.huge then
            return "null"
        end
        return tostring(v)
    elseif t == "boolean" then
        return v and "true" or "false"
    elseif t == "nil" then
        return "null"
    else
        return '"' .. json_escape(tostring(v)) .. '"'
    end
end

local function json_encode_object(tbl)
    local parts = {}
    for k, v in pairs(tbl) do
        parts[#parts + 1] = '"' .. json_escape(k) .. '":' .. json_encode_value(v)
    end
    return "{" .. table.concat(parts, ",") .. "}"
end

-- ファイル出力（ノンブロッキング・バッファ即フラッシュ・起動時2MB超ローテーション）
local event_file = nil
local last_write_count = 0
local MAX_EVENT_FILE_BYTES = 2 * 1024 * 1024

local function get_file_size(path)
    local f = io.open(path, "rb")
    if not f then return 0 end
    local size = f:seek("end") or 0
    f:close()
    return size
end

local function open_event_file(rotate_if_large)
    if event_file then
        pcall(function() event_file:close() end)
        event_file = nil
    end
    local mode = "a"
    if rotate_if_large and get_file_size(config.event_file_path) >= MAX_EVENT_FILE_BYTES then
        mode = "w"
        log("events.jsonl が上限(2MB)を超えたため切り詰めました")
    end
    local f, err = io.open(config.event_file_path, mode)
    if f then
        -- Windows の UCRT では setvbuf("line") がフルバッファリング扱いとなるため、
        -- 行書き込み時の即時反映は emit_event 内の flush() で保証する
        pcall(function() f:setvbuf("line") end)
        event_file = f
        return true
    end
    log("イベントファイルを開けません: " .. tostring(err))
    return false
end

local function emit_event(event_type, payload)
    if not event_file then
        if not open_event_file() then
            return false
        end
    end

    local record = {
        type = event_type,
        ts = math.floor(os.clock() * 1000),
        epoch = os.time(),
    }
    if payload then
        for k, v in pairs(payload) do
            record[k] = v
        end
    end

    local line = json_encode_object(record) .. "\n"
    local ok, err = pcall(function()
        event_file:write(line)
        event_file:flush()
    end)
    if not ok then
        log("書き込み失敗、再オープンします: " .. tostring(err))
        event_file = nil
        return false
    end

    -- 外部アプリ側でファイルが切り詰められた場合に備えて定期的に再オープン
    last_write_count = last_write_count + 1
    if last_write_count >= 500 then
        last_write_count = 0
        open_event_file()
    end
    return true
end

-- UObject 安全性チェック
local function is_valid(obj)
    if not obj then return false end
    local ok, valid = pcall(function() return obj:IsValid() end)
    return ok and valid == true
end

local function get_obj_addr(obj)
    if not obj then return nil end
    local ok, addr = pcall(function() return obj:GetAddress() end)
    if ok and type(addr) == "number" and addr ~= 0 then
        return addr
    end
    return nil
end

local function get_full_name(obj)
    if not is_valid(obj) then return nil end
    local ok, name = pcall(function() return obj:GetFullName() end)
    if ok and name then return tostring(name) end
    return nil
end

local function get_class_name(obj)
    if not is_valid(obj) then return nil end
    local ok, cls = pcall(function() return obj:GetClass() end)
    if not ok or not is_valid(cls) then return nil end
    local ok2, name = pcall(function() return cls:GetFName():ToString() end)
    if ok2 and name then return tostring(name) end
    return get_full_name(cls)
end

-- キャッシュ群（GameThread の UFunction 呼び出し・GUObjectArray 全走査を最小化）
local cached_pc = nil
local cached_pc_addr = nil
local last_pc_search_ms = -10000
local cached_world = nil
local cached_world_addr = nil
local cached_map_name = ""
local cached_pawn = nil
local cached_pawn_addr = nil
local cached_pawn_cls = ""
local cached_pawn_full = ""
local cached_hud = nil
local cached_hud_addr = nil
local cached_hud_msg_widget = nil
local cached_com_window_panel = nil
local cached_minigame_skip_panel = nil
local cached_sub_widget = nil
local cached_sub_radio_text = nil
local cached_sub_radio_panel = nil
local cached_msg_radio_text = nil
local cached_msg_radio_panel = nil
local cached_radio_panel = nil
local cached_subtitle_widget = nil
local cached_weapon_act = nil
local cached_max_ammo = nil
local cached_max_ammo_by_slot = {}
local cached_max_flare = nil
local cached_flare_reload_time = nil
local cached_flare_slots = nil
local cached_max_hp = nil
local last_msg_destroyed = false
local last_msg_pull_up = false
local last_msg_intro_ready = false
local last_enemy_destroyed_ms = -10000
local last_gs_search_ms = -10000
local last_non_ingame_poll_ms = 0
local cached_free_flight = nil
local cached_mission_config_full = ""
local saw_pc_lost = false
local saw_pawn_lost = false
local pending_restart_intro = false
local pending_restart_reason = ""
local initial_start_pos = nil
local pending_elapsed_reset = nil
local MISSION_START_MATCH_RADIUS_M = 200.0

local function get_actor_location_cm(pawn)
    if not is_valid(pawn) then return nil end
    local ok, loc = pcall(function() return pawn:K2_GetActorLocation() end)
    if not ok or not loc then return nil end
    local x, y, z
    local ok_xyz = pcall(function()
        x, y, z = loc.X, loc.Y, loc.Z
    end)
    if not ok_xyz or type(x) ~= "number" or type(y) ~= "number" or type(z) ~= "number" then
        return nil
    end
    return { x = x, y = y, z = z }
end

local function distance_m(a, b)
    if not a or not b then return nil end
    local dx = a.x - b.x
    local dy = a.y - b.y
    local dz = a.z - b.z
    return math.sqrt(dx * dx + dy * dy + dz * dz) / 100.0
end

local function is_ingame_map(map_name)
    if type(map_name) ~= "string" or map_name == "" then return false end
    return map_name:find("/Game/Maps/Ingame/", 1, true) ~= nil
end

-- 除外対象ミッション（プロローグ / ミッション14 / ブリーフィング前 Opening）では機体テレメトリもスキップ
local function is_excluded_ingame_map(map_name)
    if type(map_name) ~= "string" or map_name == "" then return false end
    return map_name:find("/Game/Maps/Ingame/Mission001/", 1, true) ~= nil
        or map_name:find("/Game/Maps/Ingame/Mission015/", 1, true) ~= nil
        or map_name:match("/Game/Maps/Ingame/[^/]*_Opening/") ~= nil
end

local function clear_runtime_caches()
    cached_world = nil
    cached_world_addr = nil
    cached_map_name = ""
    cached_pawn = nil
    cached_pawn_addr = nil
    cached_pawn_cls = ""
    cached_pawn_full = ""
    cached_hud = nil
    cached_hud_addr = nil
    cached_hud_msg_widget = nil
    cached_com_window_panel = nil
    cached_minigame_skip_panel = nil
    cached_sub_widget = nil
    cached_sub_radio_text = nil
    cached_sub_radio_panel = nil
    cached_msg_radio_text = nil
    cached_msg_radio_panel = nil
    cached_radio_panel = nil
    cached_subtitle_widget = nil
    cached_weapon_act = nil
    cached_max_ammo = nil
    cached_max_ammo_by_slot = {}
    cached_max_flare = nil
    cached_flare_reload_time = nil
    cached_flare_slots = nil
    cached_max_hp = nil
    last_msg_destroyed = false
    last_msg_pull_up = false
    last_msg_intro_ready = false
    last_enemy_destroyed_ms = -10000
    cached_free_flight = nil
    cached_mission_config_full = ""
end

local function get_player_controller(now_ms)
    if is_valid(cached_pc) then
        return cached_pc
    end
    cached_pc = nil
    cached_pc_addr = nil
    -- FindFirstOf の連続全走査を防ぐ（1000ms バックオフ）
    if now_ms and (now_ms - last_pc_search_ms < 1000) then
        return nil
    end
    last_pc_search_ms = now_ms or 0

    if UEHelpers and UEHelpers.GetPlayerController then
        local ok, pc = pcall(UEHelpers.GetPlayerController)
        if ok and is_valid(pc) then
            cached_pc = pc
            cached_pc_addr = get_obj_addr(pc)
            return pc
        end
    end
    local ok, pc = pcall(FindFirstOf, "PlayerController")
    if ok and is_valid(pc) then
        cached_pc = pc
        cached_pc_addr = get_obj_addr(pc)
        return pc
    end
    return nil
end

local function get_player_pawn(pc)
    if not is_valid(pc) then return nil end
    local ok, pawn = pcall(function() return pc:K2_GetPawn() end)
    if ok and is_valid(pawn) then return pawn end
    local ok2, pawn2 = pcall(function() return pc.Pawn end)
    if ok2 and is_valid(pawn2) then return pawn2 end
    -- ※ FindFirstOf("Pawn") はハンガー高速切替時に破棄途中のオブジェクトを掴み
    --    UE4SS.dll 内で EXCEPTION_ACCESS_VIOLATION を起こすため使用しない
    return nil
end

local function get_world_map_name(pc, pawn)
    local world = nil
    if is_valid(pc) then
        local ok, w = pcall(function() return pc:GetWorld() end)
        if ok and is_valid(w) then world = w end
    end
    if not is_valid(world) and UEHelpers and UEHelpers.GetWorld then
        local ok, w = pcall(UEHelpers.GetWorld)
        if ok and is_valid(w) then world = w end
    end
    if not is_valid(world) and is_valid(pawn) then
        local ok, w = pcall(function() return pawn:GetWorld() end)
        if ok and is_valid(w) then world = w end
    end
    if not is_valid(world) then
        cached_world = nil
        cached_world_addr = nil
        cached_map_name = ""
        return nil
    end

    -- 同じ UWorld なら重い GetFullName() を呼ばない
    local w_addr = get_obj_addr(world)
    if w_addr and w_addr == cached_world_addr and cached_map_name ~= "" then
        return cached_map_name, false
    end

    local world_changed = (cached_world_addr ~= nil and w_addr ~= nil and w_addr ~= cached_world_addr)
    local full = get_full_name(world)
    if not full or full == "" then
        local ok, fname = pcall(function() return world:GetFName():ToString() end)
        if ok and fname and fname ~= "" then
            full = tostring(fname)
        end
    end
    if full and full ~= "" then
        cached_world = world
        cached_world_addr = w_addr
        cached_map_name = full
        return full, world_changed
    end
    return nil, world_changed
end

-- フィールド動的バインディングキャッシュ（Pawnクラスごとに保持）
local field_cache = {}
local multi_field_cache = {}
local cached_game_state = nil
local last_aircraft_class = nil

local function get_game_state(now_ms)
    if is_valid(cached_game_state) then
        return cached_game_state
    end
    cached_game_state = nil
    -- FindFirstOf("GameStateBase") の連続全走査を防ぐ（2000ms バックオフ）
    if now_ms and (now_ms - last_gs_search_ms < 2000) then
        return nil
    end
    last_gs_search_ms = now_ms or 0

    local ok, gs = pcall(FindFirstOf, "GameStateBase")
    if ok and is_valid(gs) then
        cached_game_state = gs
        return gs
    end
    return nil
end

-- UE4SS が未定義プロパティアクセス時に返す TrivialObject 等を弾き、期待型と一致する値のみ返す
local function extract_typed_value(val, expected_type)
    local t = type(val)
    if t == "nil" then return nil end

    if expected_type == "boolean" then
        if t == "boolean" then return val end
        return nil
    elseif expected_type == "number" then
        if t == "number" and val == val and val ~= math.huge and val ~= -math.huge then
            return val
        end
        return nil
    elseif expected_type == "string" then
        if t == "string" then
            if val == "" or val == "None" or val:match("^TrivialObject:") then
                return nil
            end
            return val
        end
        if t == "userdata" then
            -- TrivialObject 等のラッパーは文字列化すると "TrivialObject: 0x..." になるため弾く
            local ok_s, s = pcall(function() return tostring(val) end)
            if ok_s and s and (s:match("^TrivialObject:") or s:match("^UObject:") or s:match("^FField:")) then
                return nil
            end
            -- FName / FText 相当の ToString() を持つ値のみ採用
            local ok_ts, ts = pcall(function() return val:ToString() end)
            if ok_ts and type(ts) == "string" and ts ~= "" and ts ~= "None" then
                return ts
            end
        end
        return nil
    end

    if t == "boolean" or t == "number" or t == "string" then
        return val
    end
    return nil
end

local function resolve_field_value(obj, logical_name, candidates, expected_type)
    if not is_valid(obj) or not candidates then return nil end
    local cached = field_cache[logical_name]
    if cached ~= nil then
        if cached == false then return nil end
        local ok, val = pcall(function() return obj[cached] end)
        local typed = nil
        if ok then typed = extract_typed_value(val, expected_type) end
        if typed ~= nil then
            return typed
        end
        field_cache[logical_name] = nil
    end

    for _, field_name in ipairs(candidates) do
        local ok, val = pcall(function() return obj[field_name] end)
        local typed = nil
        if ok then typed = extract_typed_value(val, expected_type) end
        if typed ~= nil then
            field_cache[logical_name] = field_name
            log(string.format("フィールド検出: %s -> %s", logical_name, field_name))
            return typed
        end
    end

    -- 見つからない場合も毎フレーム探索しないよう一時的に false を記録
    field_cache[logical_name] = false
    return nil
end

-- 複数の対象オブジェクト（HUD / GameState / PlayerController / Pawn など）からフィールドを解決
local function resolve_field_value_multi(targets, logical_name, candidates, expected_type)
    if not targets or not candidates then return nil end
    local cached = multi_field_cache[logical_name]
    if cached ~= nil then
        if cached == false then return nil end
        local target_obj = targets[cached.target_key]
        if is_valid(target_obj) then
            local ok, val = pcall(function() return target_obj[cached.field_name] end)
            local typed = nil
            if ok then typed = extract_typed_value(val, expected_type) end
            if typed ~= nil then
                return typed
            end
        end
        multi_field_cache[logical_name] = nil
    end

    for _, entry in ipairs(targets.order) do
        local obj = targets[entry.key]
        if is_valid(obj) then
            for _, field_name in ipairs(candidates) do
                local ok, val = pcall(function() return obj[field_name] end)
                local typed = nil
                if ok then typed = extract_typed_value(val, expected_type) end
                if typed ~= nil then
                    multi_field_cache[logical_name] = {
                        target_key = entry.key,
                        field_name = field_name,
                    }
                    log(string.format("フィールド検出: %s -> %s.%s", logical_name, entry.key, field_name))
                    return typed
                end
            end
        end
    end

    multi_field_cache[logical_name] = false
    return nil
end

local function is_player_plane_class(cls_name)
    if type(cls_name) ~= "string" then return false end
    return cls_name:match("^BP_PlayerPlane_") ~= nil
end

local function safe_call_method(obj, method_name, expected_type)
    if not is_valid(obj) then return nil end
    local ok, val = pcall(function() return obj[method_name](obj) end)
    if not ok then return nil end
    return extract_typed_value(val, expected_type)
end

local function safe_get_prop(obj, prop_name, expected_type)
    if not is_valid(obj) then return nil end
    local ok, val = pcall(function() return obj[prop_name] end)
    if not ok then return nil end
    return extract_typed_value(val, expected_type)
end

-- UWidget が画面上に表示されているか判定（ESlateVisibility: 0=Visible, 3=HitTestInvisible, 4=SelfHitTestInvisible）
local function read_widget_visible(widget)
    if not is_valid(widget) then return nil end
    local ok_vis, vis = pcall(function() return widget:GetVisibility() end)
    if ok_vis and type(vis) == "number" then
        return (vis == 0 or vis == 3 or vis == 4)
    end
    local ok_is, is_vis = pcall(function() return widget:IsVisible() end)
    if ok_is and type(is_vis) == "boolean" then
        return is_vis
    end
    return nil
end

-- UTextBlock / URichTextBlock の文字列を安全に取得
local function read_widget_text(widget)
    if not is_valid(widget) then return nil end
    local ok_gt, txt_obj = pcall(function() return widget:GetText() end)
    if not ok_gt or not txt_obj then return nil end
    local ok_ts, ts = pcall(function() return txt_obj:ToString() end)
    if ok_ts and type(ts) == "string" then
        return ts
    end
    return nil
end

-- 速度ベクトル（cm/s）の差分と重力加速度から G 負荷を推定
local prev_vel = nil
local prev_vel_ms = nil
local smooth_g = 1.0

local function estimate_g_force(pawn, now_ms)
    if not is_valid(pawn) then return nil end
    local ok, vel = pcall(function() return pawn:GetVelocity() end)
    if not ok or not vel then return nil end

    local vx, vy, vz = nil, nil, nil
    local ok_xyz = pcall(function()
        vx = vel.X
        vy = vel.Y
        vz = vel.Z
    end)
    if not ok_xyz or type(vx) ~= "number" or type(vy) ~= "number" or type(vz) ~= "number" then
        return nil
    end

    -- cm/s -> m/s
    vx, vy, vz = vx / 100.0, vy / 100.0, vz / 100.0

    if not prev_vel or not prev_vel_ms then
        prev_vel = { x = vx, y = vy, z = vz }
        prev_vel_ms = now_ms
        smooth_g = 1.0
        return smooth_g
    end

    local dt = (now_ms - prev_vel_ms) / 1000.0
    if dt < 0.18 then
        return smooth_g
    end
    if dt > 0.5 then
        -- ロードやリスポーン明けはリセット
        prev_vel = { x = vx, y = vy, z = vz }
        prev_vel_ms = now_ms
        smooth_g = 1.0
        return smooth_g
    end

    local ax = (vx - prev_vel.x) / dt
    local ay = (vy - prev_vel.y) / dt
    local az = (vz - prev_vel.z) / dt + 9.80665 -- 重力を加味（水平定常飛行で 1G）
    local g_mag = math.sqrt(ax * ax + ay * ay + az * az) / 9.80665

    prev_vel = { x = vx, y = vy, z = vz }
    prev_vel_ms = now_ms

    -- テレポート等の異常スパイクを除外
    if g_mag > 18.0 then
        return smooth_g
    end

    smooth_g = smooth_g * 0.65 + g_mag * 0.35
    return smooth_g
end

-- 機首方向 (GetActorForwardVector) と進行方向 (GetVelocity) の角度差（迎角 AoA、度）を推定
local function estimate_aoa_deg(pawn)
    if not is_valid(pawn) then return nil end
    local ok_v, vel = pcall(function() return pawn:GetVelocity() end)
    local ok_f, fwd = pcall(function() return pawn:GetActorForwardVector() end)
    if not ok_v or not ok_f or not vel or not fwd then return nil end

    local vx, vy, vz, fx, fy, fz
    local ok_xyz = pcall(function()
        vx, vy, vz = vel.X, vel.Y, vel.Z
        fx, fy, fz = fwd.X, fwd.Y, fwd.Z
    end)
    if not ok_xyz then return nil end
    if type(vx) ~= "number" or type(vy) ~= "number" or type(vz) ~= "number"
        or type(fx) ~= "number" or type(fy) ~= "number" or type(fz) ~= "number" then
        return nil
    end

    local vlen = math.sqrt(vx * vx + vy * vy + vz * vz)
    local flen = math.sqrt(fx * fx + fy * fy + fz * fz)
    if vlen < 1000.0 or flen < 0.001 then -- 10 m/s 未満は角度が不安定なため除外
        return nil
    end

    local cos_a = (vx * fx + vy * fy + vz * fz) / (vlen * flen)
    if cos_a > 1.0 then cos_a = 1.0 end
    if cos_a < -1.0 then cos_a = -1.0 end
    return math.deg(math.acos(cos_a))
end

local function reset_field_cache()
    field_cache = {}
    multi_field_cache = {}
    cached_game_state = nil
    cached_hud = nil
    cached_hud_addr = nil
    cached_hud_msg_widget = nil
    cached_com_window_panel = nil
    cached_minigame_skip_panel = nil
    cached_sub_widget = nil
    cached_sub_radio_text = nil
    cached_sub_radio_panel = nil
    cached_msg_radio_text = nil
    cached_msg_radio_panel = nil
    cached_radio_panel = nil
    cached_subtitle_widget = nil
    cached_weapon_act = nil
    cached_max_ammo = nil
    cached_max_ammo_by_slot = {}
    cached_max_flare = nil
    cached_flare_reload_time = nil
    cached_flare_slots = nil
    cached_max_hp = nil
    last_msg_destroyed = false
    last_msg_pull_up = false
    last_msg_intro_ready = false
    last_enemy_destroyed_ms = -10000
    prev_vel = nil
    prev_vel_ms = nil
    smooth_g = 1.0
end

-- 状態管理（エッジトリガー検出用）
local state = {
    missile_alert = false,
    stall = false,
    low_altitude = false,
    low_altitude_armed = false,
    high_g = false,
    low_ammo = false,
    low_ammo_by_slot = {},
    flare_low = false,
    flare_empty = false,
    flare_check_at_ms = nil,
    flare_count_at_press = nil,
    dialogue_playing = false,
    dialogue_source_active = false,
    mission_id = "",
    map_name = "",
    cutscene = false,
    cutscene_source_active = false,
    special_sequence = false,
    sequence_reason = "",
    player_is_wso = false,
    player_wso_source_active = false,
    free_flight = false,
    free_flight_source_active = false,
    mission_config = "",
    mission_grace_until_ms = 0,
    cutscene_grace_until_ms = 0,
    psm_suppress_until_ms = 0,
    last_hp = nil,
    last_flare = nil,
    last_both_flare_btn = false,
    last_both_reloading = false,
    last_kills = nil,
    last_gs_elapsed_time = nil,
    last_heartbeat_ms = 0,
    hooked_paths = {},
}

local function register_configured_hooks()
    if not config.hooks then return end
    for _, h in ipairs(config.hooks) do
        if h.path and h.event and not state.hooked_paths[h.path] then
            local ok, err = pcall(function()
                RegisterHook(h.path, function(ctx)
                    local payload = {
                        aircraft = last_aircraft_class or "",
                        source = "hook",
                        hook = h.path,
                    }
                    if type(h.active) == "boolean" then
                        payload.active = h.active
                        state.dialogue_playing = h.active
                        state.dialogue_source_active = true
                    end
                    if type(h.cutscene) == "boolean" then
                        payload.cutscene = h.cutscene
                        state.cutscene = h.cutscene
                        state.cutscene_source_active = true
                    end
                    if type(h.mission) == "string" then
                        payload.mission = h.mission
                        state.mission_id = h.mission
                    end
                    if type(h.player_is_wso) == "boolean" then
                        payload.player_is_wso = h.player_is_wso
                        state.player_is_wso = h.player_is_wso
                        state.player_wso_source_active = true
                    end
                    emit_event(h.event, payload)
                end)
            end)
            if ok then
                state.hooked_paths[h.path] = true
                log("フック登録成功: " .. h.path)
            else
                log("フック登録スキップ: " .. h.path .. " (" .. tostring(err) .. ")")
            end
        end
    end
end

local function reset_mission_state()
    last_aircraft_class = nil
    cached_pawn = nil
    cached_pawn_addr = nil
    cached_pawn_cls = ""
    cached_pawn_full = ""
    reset_field_cache()
    last_gs_search_ms = -10000
    state.last_hp = nil
    state.last_flare = nil
    state.last_both_flare_btn = false
    state.last_kills = nil
    state.last_gs_elapsed_time = nil
    state.low_altitude = false
    state.low_altitude_armed = false
    state.low_ammo = false
    state.low_ammo_by_slot = {}
    state.flare_low = false
    state.flare_empty = false
    state.flare_check_at_ms = nil
    state.flare_count_at_press = nil
    state.dialogue_playing = false
    state.special_sequence = false
    state.sequence_reason = ""
    state.free_flight = false
    state.free_flight_source_active = false
    state.mission_config = ""
    state.psm_suppress_until_ms = 0
    cached_free_flight = nil
    cached_mission_config_full = ""
end

-- メインのテレメトリ更新処理
local function tick_telemetry()
    local now_ms = math.floor(os.clock() * 1000)

    -- 非戦闘マップ・除外マップでは負荷とクラッシュリスクを下げるため 500ms 間隔でマップ名のみ確認
    if state.map_name ~= "" and (not is_ingame_map(state.map_name) or is_excluded_ingame_map(state.map_name)) then
        if now_ms - last_non_ingame_poll_ms < 500 then
            return
        end
        last_non_ingame_poll_ms = now_ms
    end

    local pc = get_player_controller(now_ms)
    if not is_valid(pc) then
        if last_aircraft_class ~= nil or is_ingame_map(state.map_name) then
            saw_pc_lost = true
        end
        cached_pc = nil
        cached_pc_addr = nil
        clear_runtime_caches()
        reset_field_cache()
        if now_ms - state.last_heartbeat_ms >= config.heartbeat_interval_ms then
            state.last_heartbeat_ms = now_ms
            emit_event("heartbeat", { in_flight = false, aircraft = "" })
        end
        return
    end

    -- マップ名を最優先で確認し、戦闘マップ (/Game/Maps/Ingame/) 以外・除外マップでは
    -- Pawn / HUD / GameState へのアクセスを一切行わない（ハンガー高速切替時のクラッシュ防止＆軽量化）
    local raw_map_name, world_changed = get_world_map_name(pc, nil)
    local map_name = raw_map_name or ""
    if map_name ~= "" and map_name ~= state.map_name then
        state.map_name = map_name
        reset_mission_state()
        saw_pc_lost = false
        saw_pawn_lost = false
        pending_restart_intro = false
        pending_restart_reason = ""
        initial_start_pos = nil
        pending_elapsed_reset = nil
        emit_event("context_changed", {
            map = state.map_name,
            aircraft = "",
            free_flight = false,
        })
    elseif is_ingame_map(state.map_name) and not is_excluded_ingame_map(state.map_name)
        and (world_changed or saw_pc_lost) then
        -- 同一戦闘マップでの MISSION RESTART（UWorld 再生成 / PlayerController 一時喪失からの復帰）
        local reason = world_changed and "world_reloaded" or "pc_recovered"
        if last_aircraft_class ~= nil then
            pending_restart_intro = true
            pending_restart_reason = reason
        end
        reset_mission_state()
        saw_pc_lost = false
        saw_pawn_lost = false
        initial_start_pos = nil
        pending_elapsed_reset = nil
        emit_event("context_changed", {
            map = state.map_name,
            aircraft = "",
            free_flight = false,
            mission_restart = true,
            restart_reason = reason,
        })
        log("ミッションリスタート検知: " .. reason)
    end

    if not is_ingame_map(state.map_name) or is_excluded_ingame_map(state.map_name) then
        cached_game_state = nil
        cached_free_flight = nil
        cached_mission_config_full = ""
        saw_pc_lost = false
        saw_pawn_lost = false
        pending_restart_intro = false
        pending_restart_reason = ""
        initial_start_pos = nil
        pending_elapsed_reset = nil
        if now_ms - state.last_heartbeat_ms >= config.heartbeat_interval_ms then
            state.last_heartbeat_ms = now_ms
            local hb = { in_flight = false, aircraft = "" }
            if state.map_name ~= "" then
                hb.map = state.map_name
            end
            emit_event("heartbeat", hb)
        end
        return
    end

    local pawn = get_player_pawn(pc)
    if not is_valid(pawn) then
        if last_aircraft_class ~= nil then
            saw_pawn_lost = true
        end
        cached_pawn = nil
        cached_pawn_addr = nil
        cached_pawn_cls = ""
        cached_pawn_full = ""
        if now_ms - state.last_heartbeat_ms >= config.heartbeat_interval_ms then
            state.last_heartbeat_ms = now_ms
            emit_event("heartbeat", { in_flight = false, aircraft = "", map = state.map_name })
        end
        return
    end

    -- 同じ Pawn インスタンスなら GetClass / GetFName / GetFullName を毎 tick 呼ばない
    local prev_pawn_addr = cached_pawn_addr
    local p_addr = get_obj_addr(pawn)
    local cls_name, full_name
    local pawn_changed = false
    if p_addr and p_addr == cached_pawn_addr and cached_pawn_cls ~= "" then
        cls_name = cached_pawn_cls
        full_name = cached_pawn_full
    else
        cls_name = get_class_name(pawn)
        -- 破棄途中や無効なクラス（"None" 等）には一切触らない
        if not cls_name or cls_name == "" or cls_name == "None" then
            cached_pawn = nil
            cached_pawn_addr = nil
            cached_pawn_cls = ""
            cached_pawn_full = ""
            return
        end
        full_name = get_full_name(pawn) or cls_name
        cached_pawn = pawn
        cached_pawn_addr = p_addr
        cached_pawn_cls = cls_name
        cached_pawn_full = full_name
        pawn_changed = (prev_pawn_addr ~= nil and p_addr ~= nil and p_addr ~= prev_pawn_addr)
    end

    local is_player_plane = is_player_plane_class(cls_name)

    -- 搭乗機（BP_PlayerPlane_）以外では HUD / GameState / プロパティにアクセスしない
    if not is_player_plane then
        if now_ms - state.last_heartbeat_ms >= config.heartbeat_interval_ms then
            state.last_heartbeat_ms = now_ms
            emit_event("heartbeat", {
                in_flight = false,
                aircraft = cls_name,
                map = state.map_name,
            })
        end
        return
    end

    -- 同一戦闘マップでの MISSION RESTART（Pawn 破棄・再生成 / Pawn アドレス差し替え）
    if last_aircraft_class ~= nil and (saw_pawn_lost or pawn_changed) then
        local reason = saw_pawn_lost and "pawn_recovered" or "pawn_replaced"
        pending_restart_intro = true
        pending_restart_reason = reason
        reset_mission_state()
        cached_pawn = pawn
        cached_pawn_addr = p_addr
        cached_pawn_cls = cls_name
        cached_pawn_full = full_name
        saw_pawn_lost = false
        emit_event("context_changed", {
            map = state.map_name,
            aircraft = cls_name,
            free_flight = false,
            mission_restart = true,
            restart_reason = reason,
        })
        log("ミッションリスタート検知: " .. reason)
    end

    -- GameState を先に取得して ElapsedTime 巻き戻り（同一オブジェクト再利用型リスタート）を検知
    -- 実機検証 (PL_Mission005 / PL_Mission007):
    --   RESTART MISSION / 初期CP / 中間CP のいずれも LiveGameState.ElapsedTime が 0 に巻き戻る。
    --   そのためここでは巻き戻りを保留記録し、直後の操作可能タイミングで初期開始座標との距離を見て
    --   「ミッション冒頭からのリスタート（鳴らす）」と「中間チェックポイント復帰（鳴らさない）」を切り分ける。
    local gs = get_game_state(now_ms)
    if is_valid(gs) then
        local gs_elapsed = safe_get_prop(gs, "ElapsedTime", "number")
        if type(gs_elapsed) == "number" then
            if state.last_gs_elapsed_time ~= nil and gs_elapsed < state.last_gs_elapsed_time and last_aircraft_class ~= nil then
                if initial_start_pos ~= nil then
                    pending_elapsed_reset = {
                        prev = state.last_gs_elapsed_time,
                        now = gs_elapsed,
                    }
                    log(string.format("ElapsedTime 巻き戻り検知（座標判定待ち）: %s -> %s", tostring(state.last_gs_elapsed_time), tostring(gs_elapsed)))
                end
            end
            state.last_gs_elapsed_time = gs_elapsed
        end
    end

    -- HUD をキャッシュして毎 tick の GetHUD を回避
    local fields = config.telemetry_fields or {}
    if not is_valid(cached_hud) then
        cached_hud = nil
        cached_hud_addr = nil
        cached_hud_msg_widget = nil
        cached_com_window_panel = nil
        cached_minigame_skip_panel = nil
        cached_sub_widget = nil
        cached_sub_radio_text = nil
        cached_sub_radio_panel = nil
        cached_msg_radio_text = nil
        cached_msg_radio_panel = nil
        cached_radio_panel = nil
        cached_subtitle_widget = nil
        local ok_h, h = pcall(function() return pc:GetHUD() end)
        if ok_h and is_valid(h) then
            cached_hud = h
            cached_hud_addr = get_obj_addr(h)
        end
    end
    local hud = cached_hud
    -- フリーフライト判定（マップ毎に1回だけ評価）
    -- 実測: 通常/フリーミッションでは /Game/Maps/Ingame/MissionXXX/MC_MissionXXX.MC_MissionXXX、
    --       フリーフライトでは動的生成の /Engine/Transient.LiveCampaignMissionConfig_* が割り当てられる
    if cached_free_flight == nil and is_valid(gs) then
        local gm = nil
        local mc = nil
        pcall(function() gm = gs.AuthorityGameMode end)
        if is_valid(gm) then
            pcall(function() mc = gm.MissionConfig end)
        end
        if is_valid(mc) then
            local mc_full = get_full_name(mc) or ""
            if mc_full ~= "" then
                cached_mission_config_full = mc_full
                cached_free_flight = (mc_full:find("/Engine/Transient.", 1, true) ~= nil)
            end
        end
    end
    local context_targets = {
        hud = hud,
        gs = gs,
        pc = pc,
        pawn = pawn,
        order = {
            { key = "hud" },
            { key = "gs" },
            { key = "pc" },
            { key = "pawn" },
        },
    }

    -- ミッションID / カットシーン（リプレイ・IGC・操縦入力無効） / プレイヤー自身WSOフラグの検出
    local mission_raw = resolve_field_value_multi(
        {
            gs = gs,
            pc = pc,
            pawn = pawn,
            order = {
                { key = "gs" },
                { key = "pc" },
                { key = "pawn" },
            },
        },
        "mission_id",
        fields.mission_id,
        "string"
    )
    local mission_str = mission_raw
    local cutscene_val = nil
    -- AC8 実機プロパティ: リプレイ中 / インゲームシネマ中 / 操縦入力無効（飛行中カットシーン）を除外
    local is_replay = safe_get_prop(pawn, "bIsReplayMode", "boolean")
    local is_igc = safe_get_prop(pawn, "bIsIGCActor", "boolean")
    local move_input_enabled = safe_get_prop(pawn, "bEnableMovmentInput", "boolean")
    local weapon_input_enabled = safe_get_prop(pawn, "bEnableWeaponInput", "boolean")
    local show_hud = nil
    if is_valid(hud) then
        show_hud = safe_get_prop(hud, "bShowHUD", "boolean")
    end
    if is_replay ~= nil or is_igc ~= nil or (config.exclude_when_input_disabled and move_input_enabled ~= nil) then
        cutscene_val = (is_replay == true)
            or (is_igc == true)
            or (config.exclude_when_input_disabled == true and move_input_enabled == false)
    end
    if cutscene_val == nil then
        cutscene_val = resolve_field_value_multi(context_targets, "cutscene", fields.cutscene, "boolean")
    end
    local player_wso_val = resolve_field_value_multi(
        {
            pc = pc,
            pawn = pawn,
            gs = gs,
            order = {
                { key = "pc" },
                { key = "pawn" },
                { key = "gs" },
            },
        },
        "player_is_wso",
        fields.player_is_wso,
        "boolean"
    )

    local context_changed = false
    if mission_str and mission_str ~= state.mission_id then
        state.mission_id = mission_str
        context_changed = true
    end
    if type(cutscene_val) == "boolean" then
        local was_cutscene = state.cutscene
        state.cutscene_source_active = true
        if cutscene_val ~= state.cutscene then
            state.cutscene = cutscene_val
            context_changed = true
            -- カットシーン明け直後の誤発火を防ぐためのグレース期間
            if was_cutscene and not cutscene_val then
                state.cutscene_grace_until_ms = now_ms + (config.post_cutscene_grace_ms or 2000)
            end
        end
    end
    if type(player_wso_val) == "boolean" then
        state.player_wso_source_active = true
        if player_wso_val ~= state.player_is_wso then
            state.player_is_wso = player_wso_val
            context_changed = true
        end
    end
    if type(cached_free_flight) == "boolean" then
        state.free_flight_source_active = true
        if cached_free_flight ~= state.free_flight or cached_mission_config_full ~= state.mission_config then
            state.free_flight = cached_free_flight
            state.mission_config = cached_mission_config_full
            context_changed = true
        end
    end
    local is_on_ground = safe_call_method(pawn, "IsOnGround", "boolean")
    local is_arresting_wire = safe_call_method(pawn, "IsArrestingWire", "boolean")
    local gear_down_rate = safe_call_method(pawn, "GetGearDownRate", "number")
    local minigame_skip_vis = nil
    if is_valid(hud) and not is_valid(cached_hud_msg_widget) then
        cached_hud_msg_widget = nil
        cached_com_window_panel = nil
        cached_minigame_skip_panel = nil
        cached_msg_radio_text = nil
        cached_msg_radio_panel = nil
        pcall(function() cached_hud_msg_widget = hud.HUDMessageWidget end)
    end
    if is_valid(cached_hud_msg_widget) then
        if not is_valid(cached_minigame_skip_panel) then
            cached_minigame_skip_panel = nil
            pcall(function() cached_minigame_skip_panel = cached_hud_msg_widget.MiniGameSkipPanel end)
        end
        if is_valid(cached_minigame_skip_panel) then
            minigame_skip_vis = read_widget_visible(cached_minigame_skip_panel)
        end
    end

    -- 空中給油・離着陸・発着艦シーケンスの検出（カットシーンとは分離して通知）
    --   takeoff:         地上/甲板上、または takeoff 中の離艦ギア格納中（初回搭乗セリフを許可）
    --   landing:         空中からのギア展開またはアレスティングワイヤー進入（搭乗セリフも保留）
    --   weapon_disabled: 空中給油等の非戦闘シーケンス（搭乗セリフも保留）
    local th_gear_min = config.gear_down_min or 0.05
    local gear_down = (config.exclude_when_landing_gear_down == true and type(gear_down_rate) == "number" and gear_down_rate > th_gear_min)
    local is_takeoff = (is_on_ground == true and is_arresting_wire ~= true)
        or (state.sequence_reason == "takeoff" and gear_down and is_arresting_wire ~= true)
    local is_landing = (not is_takeoff) and ((is_arresting_wire == true) or gear_down)
    local is_weapon_disabled_seq = (config.exclude_when_weapon_disabled == true and weapon_input_enabled == false and not (state.cutscene == true))
        or (minigame_skip_vis == true)
    local next_special_seq = is_takeoff or is_landing or is_weapon_disabled_seq
    local next_seq_reason = ""
    if is_takeoff then
        next_seq_reason = "takeoff"
    elseif is_landing then
        next_seq_reason = "landing"
    elseif is_weapon_disabled_seq then
        next_seq_reason = "weapon_disabled"
    end
    if next_special_seq ~= state.special_sequence or next_seq_reason ~= state.sequence_reason then
        state.special_sequence = next_special_seq
        state.sequence_reason = next_seq_reason
        if next_special_seq and (next_seq_reason == "takeoff" or next_seq_reason == "landing") then
            -- 途中着陸→再離陸時に 120m 未満で低高度警報が誤爆しないよう再アーム待ちに戻す
            state.low_altitude_armed = false
            state.low_altitude = false
        end
        context_changed = true
    end

    if context_changed then
        local ctx_payload = {
            aircraft = cls_name,
            map = state.map_name,
        }
        if state.mission_id ~= "" then
            ctx_payload.mission = state.mission_id
        end
        if state.cutscene_source_active then
            ctx_payload.cutscene = state.cutscene
        end
        ctx_payload.special_sequence = state.special_sequence
        ctx_payload.sequence_reason = state.sequence_reason
        if state.player_wso_source_active then
            ctx_payload.player_is_wso = state.player_is_wso
        end
        if state.free_flight_source_active then
            ctx_payload.free_flight = state.free_flight
            if state.mission_config ~= "" then
                ctx_payload.mission_config = state.mission_config
            end
        end
        emit_event("context_changed", ctx_payload)
    end

    -- 機体変更検出
    if cls_name ~= "" and cls_name ~= last_aircraft_class then
        last_aircraft_class = cls_name
        reset_field_cache()
        state.last_hp = nil
        state.last_flare = nil
        state.last_kills = nil
        state.low_altitude = false
        state.low_altitude_armed = false
        state.low_ammo = false
        state.low_ammo_by_slot = {}
        state.flare_low = false
        state.flare_empty = false
        state.flare_check_at_ms = nil
        state.flare_count_at_press = nil
        state.mission_grace_until_ms = now_ms + (config.mission_start_grace_ms or 5000)
        state.psm_suppress_until_ms = 0
        local ac_payload = {
            aircraft = cls_name,
            aircraft_full = full_name,
        }
        if state.map_name ~= "" then
            ac_payload.map = state.map_name
        end
        if state.mission_id ~= "" then
            ac_payload.mission = state.mission_id
        end
        if pending_restart_intro then
            ac_payload.restart = true
            ac_payload.restart_reason = pending_restart_reason
            pending_restart_intro = false
            pending_restart_reason = ""
        end
        emit_event("aircraft_changed", ac_payload)
        log("搭乗機検出: " .. cls_name)
    end

    -- 他セリフ再生中フラグ（実機 103/103 件で完全一致検証済み）:
    --   ① ポートレート付き: HUD.HUDMessageWidget.ComWindowPanel / HUD.CachedRadioPanel
    --   ② ポートレートなし含む全無線字幕: Sub/Msg の RadioTextWidget.RadioPanel:GetVisibility()
    --      (発話中 = 0 Visible, 非発話時 = 1 Collapsed / 2 Hidden)
    local dialogue_playing = nil
    if is_valid(hud) and not state.cutscene then
        local com_vis = nil
        if not is_valid(cached_hud_msg_widget) then
            cached_hud_msg_widget = nil
            cached_com_window_panel = nil
            cached_msg_radio_text = nil
            cached_msg_radio_panel = nil
            pcall(function() cached_hud_msg_widget = hud.HUDMessageWidget end)
        end
        if is_valid(cached_hud_msg_widget) then
            if not is_valid(cached_com_window_panel) then
                cached_com_window_panel = nil
                pcall(function() cached_com_window_panel = cached_hud_msg_widget.ComWindowPanel end)
            end
            if not is_valid(cached_msg_radio_text) then
                cached_msg_radio_text = nil
                cached_msg_radio_panel = nil
                pcall(function() cached_msg_radio_text = cached_hud_msg_widget.WBP_HUD_SubWidgets_Parts_RadioText_000 end)
            end
            if is_valid(cached_msg_radio_text) and not is_valid(cached_msg_radio_panel) then
                pcall(function() cached_msg_radio_panel = cached_msg_radio_text.RadioPanel end)
            end
        end
        if is_valid(cached_com_window_panel) then
            com_vis = read_widget_visible(cached_com_window_panel)
        end

        if not is_valid(cached_sub_widget) then
            cached_sub_widget = nil
            cached_sub_radio_text = nil
            cached_sub_radio_panel = nil
            pcall(function() cached_sub_widget = hud.SubtitleWidget end)
        end
        if is_valid(cached_sub_widget) then
            if not is_valid(cached_sub_radio_text) then
                cached_sub_radio_text = nil
                cached_sub_radio_panel = nil
                pcall(function() cached_sub_radio_text = cached_sub_widget.WBP_HUD_SubWidgets_Parts_RadioText_000 end)
            end
            if is_valid(cached_sub_radio_text) and not is_valid(cached_sub_radio_panel) then
                pcall(function() cached_sub_radio_panel = cached_sub_radio_text.RadioPanel end)
            end
        end

        local sub_rp_vis = nil
        if is_valid(cached_sub_radio_panel) then
            sub_rp_vis = read_widget_visible(cached_sub_radio_panel)
        end
        local msg_rp_vis = nil
        if is_valid(cached_msg_radio_panel) then
            msg_rp_vis = read_widget_visible(cached_msg_radio_panel)
        end

        local rp_vis = nil
        local rp = nil
        pcall(function() rp = hud.CachedRadioPanel end)
        if is_valid(rp) then
            local v = read_widget_visible(rp)
            rp_vis = (v == nil) and true or (v == true)
        elseif com_vis == nil and sub_rp_vis == nil and msg_rp_vis == nil then
            rp_vis = false
        end

        if com_vis ~= nil or rp_vis ~= nil or sub_rp_vis ~= nil or msg_rp_vis ~= nil then
            dialogue_playing = (com_vis == true)
                or (rp_vis == true)
                or (sub_rp_vis == true)
                or (msg_rp_vis == true)
        end
    end
    if dialogue_playing == nil and not state.cutscene then
        dialogue_playing = resolve_field_value_multi(context_targets, "dialogue_playing", fields.dialogue_playing, "boolean")
    end
    if type(dialogue_playing) == "boolean" then
        state.dialogue_source_active = true
        if dialogue_playing ~= state.dialogue_playing then
            state.dialogue_playing = dialogue_playing
            emit_event("dialogue_state", {
                aircraft = cls_name,
                active = dialogue_playing,
            })
        end
    end

    -- AC8 実機 (LivePlayerPlane / LiveGameObject) の確定 API を優先使用
    local altitude = safe_call_method(pawn, "GetAltitudeMeters", "number")
        or resolve_field_value(pawn, "altitude", fields.altitude, "number")
    local speed = safe_call_method(pawn, "GetSpeedMps", "number")
        or resolve_field_value(pawn, "speed", fields.speed, "number")
    local mach = type(speed) == "number" and (speed / 340.29) or nil
    local g_force = estimate_g_force(pawn, now_ms)
    local hp = safe_call_method(pawn, "GetHealth", "number")
        or resolve_field_value(pawn, "hp", fields.hp, "number")
    if cached_max_hp == nil then
        cached_max_hp = safe_call_method(pawn, "GetMaxHealth", "number")
            or safe_get_prop(pawn, "MaxHealth", "number")
    end
    local max_hp = cached_max_hp
    local is_alive = safe_call_method(pawn, "IsAlive", "boolean")
    local over_restricted_alt = nil

    local th = config.thresholds or {}
    -- 実測 (MessageTexts 照合済み): MissileAlert enum は 0=なし, 1=WARNING（ロックオン）, 2/3=MISSILE ALERT（ミサイル接近）。
    -- IsAttackedByMainWeapon / IsAttackedBySpecialWeapon はロックオン等 (enum=0/1) でも true になるため使用しない。
    local missile_alert_enum = safe_get_prop(pawn, "MissileAlert", "number")
    local missile_alert_min = th.missile_alert_min_enum or 2
    local missile_alert = nil
    if type(missile_alert_enum) == "number" then
        missile_alert = (missile_alert_enum >= missile_alert_min)
    else
        missile_alert = resolve_field_value(pawn, "missile_alert", fields.missile_alert, "boolean")
    end

    local stall = resolve_field_value(pawn, "stall", fields.stall, "boolean")

    -- 残弾・フレア（AC8 実機: PlayerWeaponActivator:GetWeaponCount(0..3), GetFlareCount()）
    -- 0=機銃（無限弾なら -1）, 1=通常ミサイル, 2=SP1, 3=SP2
    if not is_valid(cached_weapon_act) then
        cached_weapon_act = nil
        pcall(function() cached_weapon_act = pawn.PlayerWeaponActivator end)
    end
    local weapon_counts = {}
    local ammo = nil
    local max_ammo = cached_max_ammo
    local flare = nil
    local max_flare = cached_max_flare
    if is_valid(cached_weapon_act) then
        for _, slot in ipairs({
            { idx = 0, key = "gun" },
            { idx = 1, key = "msl" },
            { idx = 2, key = "sp1" },
            { idx = 3, key = "sp2" },
        }) do
            local ok_a, a = pcall(function() return cached_weapon_act:GetWeaponCount(slot.idx) end)
            if ok_a and type(a) == "number" and a >= 0 then
                weapon_counts[slot.key] = a
                local prev_max = cached_max_ammo_by_slot[slot.key]
                if not prev_max or a > prev_max then
                    cached_max_ammo_by_slot[slot.key] = a
                end
            end
        end
        ammo = weapon_counts.msl
        cached_max_ammo = cached_max_ammo_by_slot.msl
        max_ammo = cached_max_ammo

        if cached_max_flare == nil then
            cached_max_flare = safe_get_prop(cached_weapon_act, "MaxFlareCount", "number")
            max_flare = cached_max_flare
        end
        flare = safe_call_method(cached_weapon_act, "GetFlareCount", "number")
    end
    if ammo == nil then
        ammo = resolve_field_value(pawn, "ammo", fields.ammo, "number")
    end
    if max_ammo == nil then
        max_ammo = resolve_field_value(pawn, "max_ammo", fields.max_ammo, "number")
    end
    local kills = resolve_field_value(pawn, "kill_count", fields.kill_count, "number")

    -- 生存中・地上以外・非カットシーン・非特殊シーケンス・グレース期間経過後のみイベント判定
    local airborne = (is_on_ground ~= true)
    local alive = (is_alive ~= false)
    local in_cutscene = (state.cutscene == true)
    local in_special_seq = (state.special_sequence == true)
    local in_free_flight = (state.free_flight == true)
    local in_grace = (now_ms < state.mission_grace_until_ms) or (now_ms < state.cutscene_grace_until_ms)
    local active_flight = alive and not in_cutscene and not in_special_seq and not in_free_flight and not in_grace

    -- 初回開始座標の記録および ElapsedTime 巻き戻りの種別確定（通常飛行 / 離陸・発艦開始時）
    local at_playable_state = alive and not in_cutscene and not in_free_flight
        and (not in_special_seq or state.sequence_reason == "takeoff")
    if at_playable_state then
        if initial_start_pos == nil then
            local loc = get_actor_location_cm(pawn)
            if loc then
                initial_start_pos = loc
                log(string.format("ミッション開始座標を記録: x=%.0f y=%.0f z=%.0f", loc.x, loc.y, loc.z))
            end
        elseif pending_elapsed_reset ~= nil then
            local info = pending_elapsed_reset
            pending_elapsed_reset = nil
            local cur_pos = get_actor_location_cm(pawn)
            local dist_m = distance_m(cur_pos, initial_start_pos)
            if dist_m ~= nil and dist_m <= MISSION_START_MATCH_RADIUS_M then
                local rounded_dist = math.floor(dist_m + 0.5)
                state.last_hp = nil
                state.last_flare = nil
                state.last_kills = nil
                state.low_altitude = false
                state.low_altitude_armed = false
                state.low_ammo = false
                state.low_ammo_by_slot = {}
                state.flare_low = false
                state.flare_empty = false
                state.flare_check_at_ms = nil
                state.flare_count_at_press = nil
                state.mission_grace_until_ms = now_ms + (config.mission_start_grace_ms or 5000)
                state.psm_suppress_until_ms = 0
                in_grace = true
                active_flight = false
                emit_event("context_changed", {
                    map = state.map_name,
                    aircraft = cls_name,
                    free_flight = false,
                    mission_restart = true,
                    restart_reason = "elapsed_time_reset",
                    elapsed_prev = info.prev,
                    elapsed_now = info.now,
                    start_dist_m = rounded_dist,
                })
                local ac_payload = {
                    aircraft = cls_name,
                    aircraft_full = full_name,
                    map = state.map_name,
                    restart = true,
                    restart_reason = "elapsed_time_reset",
                    start_dist_m = rounded_dist,
                }
                if state.mission_id ~= "" then
                    ac_payload.mission = state.mission_id
                end
                emit_event("aircraft_changed", ac_payload)
                log(string.format("ミッションリスタート確定: elapsed %s -> %s, dist=%dm", tostring(info.prev), tostring(info.now), rounded_dist))
            else
                -- 中間チェックポイント復帰: 搭乗セリフは鳴らさず、誤爆防止用の状態だけ安全リセット
                state.last_hp = nil
                state.last_flare = nil
                state.low_altitude = false
                state.low_altitude_armed = false
                state.mission_grace_until_ms = now_ms + (config.mission_start_grace_ms or 5000)
                state.psm_suppress_until_ms = 0
                in_grace = true
                active_flight = false
                local rounded_dist = dist_m and math.floor(dist_m + 0.5) or -1
                emit_event("context_changed", {
                    map = state.map_name,
                    aircraft = cls_name,
                    free_flight = false,
                    checkpoint_restart = true,
                    elapsed_prev = info.prev,
                    elapsed_now = info.now,
                    start_dist_m = rounded_dist,
                })
                log(string.format("中間チェックポイント復帰（搭乗セリフ抑止）: elapsed %s -> %s, dist=%dm", tostring(info.prev), tostring(info.now), rounded_dist))
            end
        end
    end

    -- 高度が一度安全高度を超えたら低高度警報をアーム（開始高度 100m での誤爆防止）
    if active_flight and airborne and type(altitude) == "number" and th.low_altitude_arm_m then
        if altitude >= th.low_altitude_arm_m then
            state.low_altitude_armed = true
        end
    end

    -- 1. ミサイル警報
    if active_flight and type(missile_alert) == "boolean" then
        if missile_alert and not state.missile_alert then
            emit_event("missile_alert", {
                aircraft = cls_name,
                missile_alert_enum = missile_alert_enum,
            })
        end
        state.missile_alert = missile_alert
    elseif in_cutscene or in_grace then
        state.missile_alert = false
    end

    -- 操縦入力の取得（ハイGターン判定と PSM 抑止判定で共用）
    local input_brake = nil
    local input_throttle = nil
    local aoa_deg = nil
    if active_flight then
        input_brake = safe_get_prop(pawn, "InputBrake", "number")
        input_throttle = safe_get_prop(pawn, "InputThrottle", "number")
        if th.psm_suppress_enabled ~= false then
            local brake_min = th.high_g_brake_min or 0.5
            local throttle_min = th.high_g_throttle_min or 0.5
            local psm_input = (type(input_brake) == "number" and input_brake >= brake_min)
                and (type(input_throttle) == "number" and input_throttle >= throttle_min)
            if psm_input then
                local until_ms = now_ms + (th.psm_suppress_ms or 3000)
                if until_ms > state.psm_suppress_until_ms then
                    state.psm_suppress_until_ms = until_ms
                end
            end
            -- 低速域に入ったときのみ迎角を計算して負荷を抑える
            if airborne and type(speed) == "number" and th.stall_speed_mps and speed > 10.0 and speed < (th.stall_speed_mps * 1.8) then
                aoa_deg = estimate_aoa_deg(pawn)
                if type(aoa_deg) == "number" and aoa_deg >= (th.psm_aoa_deg or 30.0) then
                    local until_ms = now_ms + (th.psm_aoa_grace_ms or 1500)
                    if until_ms > state.psm_suppress_until_ms then
                        state.psm_suppress_until_ms = until_ms
                    end
                end
            end
        end
    else
        state.psm_suppress_until_ms = 0
    end
    local psm_suppressed = (th.psm_suppress_enabled ~= false) and (now_ms < state.psm_suppress_until_ms)

    -- 2. 失速警報（専用フラグが無い場合は空中低速フォールバック / PSM 中は抑止）
    local effective_stall = stall
    if effective_stall == nil and airborne and active_flight and type(speed) == "number" and th.stall_speed_mps then
        effective_stall = speed > 10.0 and speed < th.stall_speed_mps
    end
    if active_flight and type(effective_stall) == "boolean" then
        if psm_suppressed then
            -- PSM 終了後にまだ通常失速している場合は鳴らせるよう false 扱いにしておく
            state.stall = false
        else
            if effective_stall and not state.stall then
                emit_event("stall_warning", {
                    aircraft = cls_name,
                    speed_mps = speed,
                    aoa_deg = aoa_deg,
                })
            end
            state.stall = effective_stall
        end
    elseif in_cutscene or in_grace then
        state.stall = false
    end

    -- 3. 低高度警報（既定では HUDMessageWidget.MessageTexts の "PULL UP" を正判定とする）
    local use_hud_pull_up = (th.use_hud_pull_up ~= false)
    local use_sea_level_fallback = (not use_hud_pull_up) or (th.low_altitude_use_sea_level_fallback == true)
    if use_sea_level_fallback then
        if active_flight and airborne and state.low_altitude_armed and type(altitude) == "number" and th.low_altitude_m then
            local is_low = altitude > 5 and altitude < th.low_altitude_m
            if is_low and not state.low_altitude then
                emit_event("low_altitude", { aircraft = cls_name, altitude_m = altitude, source = "sea_level" })
            end
            state.low_altitude = is_low
        elseif in_cutscene or in_grace then
            state.low_altitude = false
        end
    end

    -- 4. 高G負荷（実機ハイGターン操作: InputThrottle >= 0.5 かつ InputBrake >= 0.5）
    if active_flight and type(g_force) == "number" and th.high_g then
        local is_high_g = math.abs(g_force) >= th.high_g
        if is_high_g and th.require_high_g_turn_input then
            local brake_min = th.high_g_brake_min or 0.5
            local throttle_min = th.high_g_throttle_min or 0.5
            is_high_g = (type(input_brake) == "number" and input_brake >= brake_min)
                and (type(input_throttle) == "number" and input_throttle >= throttle_min)
        end
        if is_high_g and not state.high_g then
            emit_event("high_g", {
                aircraft = cls_name,
                g = g_force,
                brake = input_brake,
                throttle = input_throttle,
            })
        end
        state.high_g = is_high_g
    elseif in_cutscene or in_grace then
        state.high_g = false
    end

    -- 5. 被弾（HP低下）
    if active_flight and type(hp) == "number" then
        if state.last_hp and hp < state.last_hp - 0.5 then
            emit_event("damage_taken", {
                aircraft = cls_name,
                hp = hp,
                delta = hp - state.last_hp,
            })
        end
        state.last_hp = hp
    elseif not active_flight then
        state.last_hp = nil
    end

    -- 6. 残弾低下（機銃・通常ミサイル・SP1・SP2 の各有限弾スロットを監視、残弾ゼロも含む）
    if active_flight and th.low_ammo_ratio then
        local checked_any = false
        for _, slot_key in ipairs({ "gun", "msl", "sp1", "sp2" }) do
            local cur = weapon_counts[slot_key]
            local mx = cached_max_ammo_by_slot[slot_key]
            if type(cur) == "number" and type(mx) == "number" and mx > 0 then
                checked_any = true
                local is_low_slot = (cur / mx) <= th.low_ammo_ratio
                if is_low_slot and not state.low_ammo_by_slot[slot_key] then
                    emit_event("low_ammo", {
                        aircraft = cls_name,
                        slot = slot_key,
                        ammo = cur,
                        max_ammo = mx,
                    })
                end
                state.low_ammo_by_slot[slot_key] = is_low_slot
            end
        end
        if not checked_any and type(ammo) == "number" and type(max_ammo) == "number" and max_ammo > 0 then
            local is_low_ammo = (ammo / max_ammo) <= th.low_ammo_ratio
            if is_low_ammo and not state.low_ammo then
                emit_event("low_ammo", { aircraft = cls_name, slot = "msl", ammo = ammo, max_ammo = max_ammo })
            end
            state.low_ammo = is_low_ammo
        end
    end

    -- 6.5. フレア使用・残量低下・枯渇・リロード中不発
    -- ※ 実測により bActivateFlareL / bActivateFlareR はリロード中フラグではなく
    --    L3 / R3 の入力パルス（同時押し時のみ発動）と判明。
    --    or 判定だと L3 のみ・R3 のみ押下で誤発火するため、両方 true の立ち上がりエッジで
    --    チェックを予約し、一定時間後に残数が減らず 1 発以上残っている（かつ満タン未満の）
    --    場合のみ左右ともリロード中（flare_reloading）と判定する。
    local flare_l = safe_get_prop(pawn, "bActivateFlareL", "boolean")
    local flare_r = safe_get_prop(pawn, "bActivateFlareR", "boolean")
    local both_flare_btn = (flare_l == true and flare_r == true)
    local flare_btn_edge = both_flare_btn and not state.last_both_flare_btn
    state.last_both_flare_btn = both_flare_btn

    if is_valid(cached_weapon_act) then
        if cached_flare_reload_time == nil then
            cached_flare_reload_time = safe_get_prop(cached_weapon_act, "FlareReloadTime", "number")
        end
        if cached_flare_slots == nil then
            cached_flare_slots = safe_get_prop(cached_weapon_act, "FlareNumberOfSlots", "number")
        end
    end

    -- 以前の誤判定で true が残らないよう外部アプリの both_reloading は常に false に保つ
    if state.last_both_reloading then
        state.last_both_reloading = false
        emit_event("flare_reload_state", {
            aircraft = cls_name,
            both_reloading = false,
            flare = flare,
        })
    end

    if active_flight and type(flare) == "number" then
        local deployed = (state.last_flare ~= nil and flare < state.last_flare)
        local is_empty = (flare == 0)
        local is_low_flare = (flare > 0 and type(max_flare) == "number" and max_flare > 0 and th.low_flare_ratio ~= nil)
            and ((flare / max_flare) <= th.low_flare_ratio)

        -- 実際に発射できたらリロード中チェックをキャンセル（片方残っていた場合の誤爆を完全防止）
        if deployed then
            state.flare_check_at_ms = nil
            state.flare_count_at_press = nil
        elseif flare_btn_edge then
            local flare_input_ok = safe_get_prop(pawn, "bEnableFlareInput", "boolean")
            if flare_input_ok ~= false then
                if is_empty then
                    state.flare_check_at_ms = nil
                    state.flare_count_at_press = nil
                    emit_event("flare_empty", { aircraft = cls_name, flare = flare, max_flare = max_flare, source = "press" })
                elseif type(max_flare) ~= "number" or max_flare <= 0 or flare < max_flare then
                    state.flare_check_at_ms = now_ms + (config.flare_reloading_check_delay_ms or 350)
                    state.flare_count_at_press = flare
                else
                    state.flare_check_at_ms = nil
                    state.flare_count_at_press = nil
                end
            end
        end

        -- 押下後しばらく待っても残数が減らず 1 以上残っている（かつ満タン未満） -> 左右ともリロード中と確定
        if state.flare_check_at_ms and now_ms >= state.flare_check_at_ms then
            local count_at_press = state.flare_count_at_press
            state.flare_check_at_ms = nil
            state.flare_count_at_press = nil
            if type(count_at_press) == "number" and flare >= count_at_press and flare > 0
                and (type(max_flare) ~= "number" or max_flare <= 0 or flare < max_flare) then
                emit_event("flare_reloading", {
                    aircraft = cls_name,
                    flare = flare,
                    max_flare = max_flare,
                    source = "no_decrease",
                })
            end
        end

        local emitted_priority_flare = false
        if is_empty and not state.flare_empty then
            emit_event("flare_empty", { aircraft = cls_name, flare = flare, max_flare = max_flare })
            emitted_priority_flare = true
        elseif is_low_flare and not state.flare_low then
            emit_event("flare_low", { aircraft = cls_name, flare = flare, max_flare = max_flare })
            emitted_priority_flare = true
        end

        -- 枯渇 / 残量低下の初回発話と二重にならないように flare_deployed を送信
        if deployed and not emitted_priority_flare then
            emit_event("flare_deployed", { aircraft = cls_name, flare = flare, max_flare = max_flare })
        end

        state.flare_empty = is_empty
        state.flare_low = is_low_flare
        state.last_flare = flare
    elseif not active_flight then
        state.last_flare = nil
        state.last_both_flare_btn = false
        state.flare_check_at_ms = nil
        state.flare_count_at_press = nil
    end

    -- 7. 敵機撃墜・地上目標破壊
    -- （HUDMessageWidget.MessageTexts の "DESTROYED" / "撃破" / "撃墜" のみを正判定とする。
    --   LastFiredWeaponTarget:IsAlive() 監視は自己破壊型ターゲット等を撃破と誤検知するため使用しない。）

    -- HUDMessageWidget.MessageTexts の監視:
    --   ① 通常戦闘中 (active_flight): "DESTROYED" / "撃破" / "撃墜" で enemy_destroyed を発火
    --   ② 通常戦闘中 (active_flight): "PULL UP" で low_altitude（対地接近警報）を発火
    --      （※ "CAUTION" は被弾中 "CAUTION | DAMAGED" にも出るため対象外）
    --   ③ 非カットシーン中 (発艦/離陸シーケンス含む): "CLEARED FOR TAKEOFF" で intro_ready を通知
    --      （※ "START MISSION" は離陸前カットシーン直前のダミー遷移で一瞬出ることがあるため除外）
    if (active_flight or (alive and not in_cutscene)) and is_valid(cached_hud_msg_widget) then
        local check_destroyed = active_flight
        local check_pull_up = use_hud_pull_up
        local check_intro_ready = (state.sequence_reason == "takeoff") or (state.special_sequence and not active_flight)
        local has_destroyed = false
        local has_pull_up = false
        local has_intro_ready = false
        local intro_trigger_text = ""
        if check_destroyed or check_pull_up or check_intro_ready then
            pcall(function()
                local arr = cached_hud_msg_widget.MessageTexts
                if arr and arr.ForEach then
                    local ok_n, arr_n = pcall(function() return arr:GetArrayNum() end)
                    if ok_n and type(arr_n) == "number" and arr_n == 0 then
                        return
                    end
                    arr:ForEach(function(_, elem)
                        if (not check_destroyed or has_destroyed)
                            and (not check_pull_up or has_pull_up)
                            and (not check_intro_ready or has_intro_ready) then
                            return
                        end
                        local v = elem
                        local ok_g, gv = pcall(function() return elem:get() end)
                        if ok_g and gv ~= nil then
                            v = gv
                        end
                        local s = nil
                        if type(v) == "string" then
                            s = v
                        elseif v ~= nil then
                            local ok_ts, ts = pcall(function() return v:ToString() end)
                            if ok_ts and type(ts) == "string" then
                                s = ts
                            elseif is_valid(v) then
                                s = read_widget_text(v)
                            end
                        end
                        if type(s) == "string" then
                            local up = s:upper()
                            if check_destroyed and not has_destroyed
                                and (up:find("DESTROYED", 1, true) or s:find("撃破", 1, true) or s:find("撃墜", 1, true)) then
                                has_destroyed = true
                            end
                            -- カットシーン中・グレース中も PULL UP 表示状態を同期して、直後の持ち越し誤爆を防ぐ
                            if check_pull_up and not has_pull_up and up:find("PULL UP", 1, true) then
                                has_pull_up = true
                            end
                            if check_intro_ready and not has_intro_ready and up:find("CLEARED FOR TAKEOFF", 1, true) then
                                has_intro_ready = true
                                intro_trigger_text = s
                            end
                        end
                    end)
                end
            end)
        end
        if active_flight then
            if has_destroyed and not last_msg_destroyed then
                if now_ms - last_enemy_destroyed_ms >= 1500 then
                    last_enemy_destroyed_ms = now_ms
                    emit_event("enemy_destroyed", {
                        aircraft = cls_name,
                        source = "message_texts",
                    })
                end
            end
            last_msg_destroyed = has_destroyed

            if use_hud_pull_up then
                if has_pull_up and not last_msg_pull_up then
                    emit_event("low_altitude", {
                        aircraft = cls_name,
                        altitude_m = altitude,
                        source = "hud_pull_up",
                    })
                end
                last_msg_pull_up = has_pull_up
            end
        else
            last_msg_destroyed = false
            if use_hud_pull_up then
                -- 非 active_flight 時も現在の表示状態を保持（カットシーン直後に既に点灯中なら鳴らさない）
                last_msg_pull_up = has_pull_up
            else
                last_msg_pull_up = false
            end
        end
        if has_intro_ready and not last_msg_intro_ready then
            emit_event("intro_ready", {
                aircraft = cls_name,
                text = intro_trigger_text,
            })
        end
        last_msg_intro_ready = has_intro_ready
    elseif not (alive and not in_cutscene) then
        last_msg_intro_ready = false
    end
    if active_flight and type(kills) == "number" then
        if state.last_kills and kills > state.last_kills then
            emit_event("enemy_destroyed", { aircraft = cls_name, kills = kills })
        end
        state.last_kills = kills
    end

    -- ハートビート
    if now_ms - state.last_heartbeat_ms >= config.heartbeat_interval_ms then
        state.last_heartbeat_ms = now_ms
        over_restricted_alt = safe_call_method(pawn, "IsOverRestrictedAltitude", "boolean")
        local hb_brake = input_brake ~= nil and input_brake or safe_get_prop(pawn, "InputBrake", "number")
        local hb = {
            in_flight = true,
            aircraft = cls_name,
            altitude_m = altitude,
            speed = speed,
            mach = mach,
            g = g_force,
            hp = hp,
            max_hp = max_hp,
            ammo = ammo,
            max_ammo = max_ammo,
            gun_ammo = weapon_counts.gun,
            sp1_ammo = weapon_counts.sp1,
            sp2_ammo = weapon_counts.sp2,
            flare = flare,
            max_flare = max_flare,
            flare_l = flare_l,
            flare_r = flare_r,
            missile_alert_enum = missile_alert_enum,
            on_ground = is_on_ground,
            arresting_wire = is_arresting_wire,
            gear_down_rate = gear_down_rate,
            minigame_skip_vis = minigame_skip_vis,
            special_sequence = state.special_sequence,
            sequence_reason = state.sequence_reason,
            over_restricted_alt = over_restricted_alt,
            move_input = move_input_enabled,
            weapon_input = weapon_input_enabled,
            show_hud = show_hud,
            in_grace = in_grace,
            low_alt_armed = state.low_altitude_armed,
            brake = hb_brake,
            throttle = input_throttle,
            aoa_deg = aoa_deg,
            psm_suppressed = psm_suppressed,
            gs_elapsed = state.last_gs_elapsed_time,
        }
        if state.dialogue_source_active then
            hb.dialogue_playing = state.dialogue_playing
        end
        if state.map_name ~= "" then
            hb.map = state.map_name
        end
        if state.mission_id ~= "" then
            hb.mission = state.mission_id
        end
        if state.cutscene_source_active then
            hb.cutscene = state.cutscene
        end
        if state.player_wso_source_active then
            hb.player_is_wso = state.player_is_wso
        end
        if state.free_flight_source_active then
            hb.free_flight = state.free_flight
            if state.mission_config ~= "" then
                hb.mission_config = state.mission_config
            end
        end
        emit_event("heartbeat", hb)
    end
end

-- 初期化
setup_portable_companion()
log("起動しました。イベント出力先: " .. config.event_file_path)
open_event_file(true)
launch_companion_if_configured()
emit_event("mod_started", { version = config.mod_version or "0.1.0" })
register_configured_hooks()

-- 定期ループ登録（UObject への安全なアクセスのため GameThread 上で実行）
-- ※ 毎回クロージャを生成すると UE4SS のレジストリで Ref was not function が発生し
--    tick_pending が永久ロックされる恐れがあるため、固定関数を使い回しタイムアウト解除も入れる
local tick_pending = false
local tick_pending_since_ms = 0

local function run_tick_safe()
    local ok, err = pcall(tick_telemetry)
    if not ok then
        log("tick エラー: " .. tostring(err))
    end
    tick_pending = false
end

if LoopAsync then
    LoopAsync(config.poll_interval_ms, function()
        local now_ms = math.floor(os.clock() * 1000)
        if tick_pending then
            if now_ms - tick_pending_since_ms >= 2000 then
                log("警告: tick_pending をタイムアウト解除しました")
                tick_pending = false
            else
                return false
            end
        end
        if ExecuteInGameThread then
            tick_pending = true
            tick_pending_since_ms = now_ms
            local ok = pcall(ExecuteInGameThread, run_tick_safe)
            if not ok then
                tick_pending = false
            end
        else
            run_tick_safe()
        end
        return false -- 継続
    end)
else
    log("警告: LoopAsync が利用できません。UE4SS のバージョンを確認してください。")
end

-- ホットキー登録（F8: プローブダンプ / F9: テストミサイル警報）
if config.probe_hotkey_enabled and RegisterKeyBind and Key then
    pcall(function()
        local ok_probe, probe_mod = pcall(require, "probe")
        if ok_probe and probe_mod and probe_mod.run then
            local probe_deps = {
                config = config,
                is_valid = is_valid,
                get_player_controller = get_player_controller,
                get_player_pawn = get_player_pawn,
                get_world_map_name = get_world_map_name,
                get_full_name = get_full_name,
                get_class_name = get_class_name,
                get_obj_addr = get_obj_addr,
                safe_call_method = safe_call_method,
                safe_get_prop = safe_get_prop,
                read_widget_visible = read_widget_visible,
                read_widget_text = read_widget_text,
                emit_event = emit_event,
                log = log,
            }
            RegisterKeyBind(Key.F8, {}, function()
                ExecuteInGameThread(function()
                    probe_mod.run(probe_deps)
                end)
            end)
        else
            log("probe.lua の読み込みをスキップしました: " .. tostring(probe_mod))
        end
        log("ホットキー登録: F8 = プローブダンプ")
    end)
    pcall(function()
        RegisterKeyBind(Key.F9, {}, function()
            -- GameThread 経由で event_file 書き込みのスレッド競合を防止
            ExecuteInGameThread(function()
                emit_event("missile_alert", {
                    aircraft = last_aircraft_class or "BP_PlayerPlane_Test_F15E_C",
                    source = "hotkey_test",
                })
                log("F9 テストイベント送信: missile_alert")
            end)
        end)
        log("ホットキー登録: F9 = テストイベント送信")
    end)
end

