-- ACE COMBAT 8 WSO Telemetry Mod - F8 プローブダンプモジュール（開発用）
-- probe_hotkey_enabled = true のときだけ main.lua から読み込まれます。

local M = {}

function M.run(deps)
    local config = deps.config
    local is_valid = deps.is_valid
    local get_player_controller = deps.get_player_controller
    local get_player_pawn = deps.get_player_pawn
    local get_world_map_name = deps.get_world_map_name
    local get_full_name = deps.get_full_name
    local get_class_name = deps.get_class_name
    local get_obj_addr = deps.get_obj_addr
    local safe_call_method = deps.safe_call_method
    local safe_get_prop = deps.safe_get_prop
    local read_widget_visible = deps.read_widget_visible
    local read_widget_text = deps.read_widget_text
    local emit_event = deps.emit_event
    local log = deps.log

-- F8 プローブ: UClass のプロパティと関数一覧をファイルへダンプ
local function dump_object_info(file, label, obj)
    file:write(string.format("\n=== %s ===\n", label))
    if not is_valid(obj) then
        file:write("  (invalid / nil)\n")
        return
    end
    file:write("  FullName: " .. tostring(get_full_name(obj)) .. "\n")
    file:write("  Class:    " .. tostring(get_class_name(obj)) .. "\n")

    local cls = nil
    pcall(function() cls = obj:GetClass() end)
    if not is_valid(cls) then return end

    -- プロパティ一覧
    file:write("  -- Properties --\n")
    pcall(function()
        local current = cls
        local depth = 0
        while is_valid(current) and depth < 5 do
            local cname = get_class_name(current) or "?"
            file:write(string.format("    [Class: %s]\n", tostring(get_full_name(current) or cname)))
            current:ForEachProperty(function(prop)
                local pname = "?"
                local ptype = "?"
                pcall(function() pname = prop:GetFName():ToString() end)
                pcall(function() ptype = prop:GetClass():GetFName():ToString() end)
                file:write(string.format("      %s : %s\n", tostring(pname), tostring(ptype)))
            end)
            local super = nil
            pcall(function() super = current:GetSuperStruct() end)
            current = super
            depth = depth + 1
        end
    end)

    -- 関数一覧
    file:write("  -- Functions --\n")
    pcall(function()
        local current = cls
        local depth = 0
        while is_valid(current) and depth < 4 do
            current:ForEachFunction(function(fn)
                local fname = "?"
                pcall(function() fname = fn:GetFName():ToString() end)
                file:write(string.format("      %s\n", tostring(fname)))
            end)
            local super = nil
            pcall(function() super = current:GetSuperStruct() end)
            current = super
            depth = depth + 1
        end
    end)
end

local function write_probe_dump(target_path, content)
    local f, err = io.open(target_path, "w")
    if not f then
        return false, err
    end
    f:write(content)
    f:close()
    return true, nil
end

local function sanitize_filename(s)
    s = tostring(s or "unknown")
    local tail = s:match("([^/\\:%.]+)$") or s
    tail = tail:gsub("[^a-zA-Z0-9_-]", "_")
    if #tail > 40 then
        tail = tail:sub(1, 40)
    end
    return tail
end

local function run_probe_dump()
    local pc = get_player_controller()
    local pawn = get_player_pawn(pc)
    local hud = nil
    if is_valid(pc) then
        pcall(function() hud = pc:GetHUD() end)
    end
    local gs = nil
    pcall(function() gs = FindFirstOf("GameStateBase") end)
    local world_map = get_world_map_name(pc, pawn)

    local buf = {}
    local writer = {
        write = function(_, s)
            buf[#buf + 1] = tostring(s)
        end,
    }

    writer:write("ACE COMBAT 8 WSO Telemetry Probe Dump\n")
    writer:write("Timestamp: " .. os.date("%Y-%m-%d %H:%M:%S") .. "\n")
    writer:write("World/Map: " .. tostring(world_map or "(unknown)") .. "\n")

    dump_object_info(writer, "PlayerPawn", pawn)
    dump_object_info(writer, "PlayerController", pc)
    dump_object_info(writer, "HUD", hud)
    dump_object_info(writer, "GameState", gs)

    -- フリーフライト判定等のため GameMode / PlayerState / GameInstance と現在値を追加ダンプ
    local gm = nil
    local ps = nil
    local gi = nil
    if is_valid(gs) then pcall(function() gm = gs.AuthorityGameMode end) end
    if is_valid(pc) then pcall(function() ps = pc.PlayerState end) end
    pcall(function() gi = FindFirstOf("GameInstance") end)
    dump_object_info(writer, "GameMode", gm)
    dump_object_info(writer, "PlayerState", ps)
    dump_object_info(writer, "GameInstance", gi)

    local function dump_scalar_values(label, obj, max_depth, keyword_filter)
        if not is_valid(obj) then
            writer:write(string.format("\n=== %s Scalar Values ===\n  (invalid / nil)\n", label))
            return
        end
        writer:write(string.format("\n=== %s Scalar Values ===\n", label))
        writer:write("  FullName: " .. tostring(get_full_name(obj)) .. "\n")
        writer:write("  Class:    " .. tostring(get_class_name(obj)) .. "\n")
        pcall(function()
            local current = obj:GetClass()
            local depth = 0
            local limit = max_depth or 4
            while is_valid(current) and depth < limit do
                current:ForEachProperty(function(prop)
                    local pname = ""
                    local ptype = ""
                    pcall(function() pname = prop:GetFName():ToString() end)
                    pcall(function() ptype = prop:GetClass():GetFName():ToString() end)
                    local matched = true
                    if keyword_filter then
                        local low = pname:lower()
                        matched = low:find("free", 1, true) ~= nil
                            or low:find("mode", 1, true) ~= nil
                            or low:find("mission", 1, true) ~= nil
                            or low:find("campaign", 1, true) ~= nil
                            or low:find("sortie", 1, true) ~= nil
                            or low:find("online", 1, true) ~= nil
                            or low:find("playtype", 1, true) ~= nil
                            or low:find("stage", 1, true) ~= nil
                            or low:find("difficulty", 1, true) ~= nil
                            or low:find("state", 1, true) ~= nil
                            or low:find("type", 1, true) ~= nil
                            or low:find("infinite", 1, true) ~= nil
                            or low:find("unlimited", 1, true) ~= nil
                            or low:find("ammo", 1, true) ~= nil
                            or low:find("restart", 1, true) ~= nil
                            or low:find("reset", 1, true) ~= nil
                            or low:find("retry", 1, true) ~= nil
                            or low:find("checkpoint", 1, true) ~= nil
                            or low:find("phase", 1, true) ~= nil
                            or low:find("time", 1, true) ~= nil
                            or low:find("elapsed", 1, true) ~= nil
                            or low:find("score", 1, true) ~= nil
                            or low:find("kill", 1, true) ~= nil
                            or low:find("count", 1, true) ~= nil
                            or low:find("start", 1, true) ~= nil
                            or low:find("begin", 1, true) ~= nil
                    end
                    if matched then
                        if ptype == "BoolProperty" or ptype == "IntProperty" or ptype == "ByteProperty"
                            or ptype == "EnumProperty" or ptype == "FloatProperty" or ptype == "DoubleProperty"
                            or ptype == "StrProperty" or ptype == "NameProperty" then
                            local ok_v, v = pcall(function() return obj[pname] end)
                            local val_str = "ERR"
                            if ok_v then
                                if ptype == "NameProperty" or ptype == "StrProperty" then
                                    local ok_s, s = pcall(function() return v:ToString() end)
                                    val_str = ok_s and tostring(s) or tostring(v)
                                else
                                    val_str = tostring(v)
                                end
                            end
                            writer:write(string.format("  %s (%s) = %s\n", pname, ptype, val_str))
                        elseif ptype == "ObjectProperty" then
                            local ok_v, v = pcall(function() return obj[pname] end)
                            if ok_v and is_valid(v) then
                                writer:write(string.format("  %s (Object) = %s\n", pname, tostring(get_class_name(v))))
                            elseif ok_v then
                                writer:write(string.format("  %s (Object) = nil\n", pname))
                            end
                        end
                    end
                end)
                local super = nil
                pcall(function() super = current:GetSuperStruct() end)
                current = super
                depth = depth + 1
            end
        end)
    end

    dump_scalar_values("GameMode", gm, 4, false)
    dump_scalar_values("GameState", gs, 2, false)
    dump_scalar_values("PlayerState", ps, 2, true)
    dump_scalar_values("GameInstance", gi, 2, true)

    -- フリーフライト判定の最有力サブオブジェクトを追加ダンプ
    local gm_mission_cfg = nil
    local gm_phase_trans = nil
    local gi_state_mgr = nil
    local gi_map_mgr = nil
    local gi_user_mgr = nil
    if is_valid(gm) then
        pcall(function() gm_mission_cfg = gm.MissionConfig end)
        pcall(function() gm_phase_trans = gm.PhaseTransition end)
    end
    if is_valid(gi) then
        pcall(function() gi_state_mgr = gi.GameInstanceStateManager_ end)
        pcall(function() gi_map_mgr = gi.MapChangeManager_ end)
        pcall(function() gi_user_mgr = gi.UserDataManager_ end)
    end
    dump_object_info(writer, "GameMode.PhaseTransition", gm_phase_trans)
    dump_scalar_values("GameMode.MissionConfig", gm_mission_cfg, 3, false)
    dump_scalar_values("GameMode.PhaseTransition", gm_phase_trans, 3, false)
    dump_scalar_values("PlayerController", pc, 2, true)
    dump_object_info(writer, "GameInstance.GameInstanceStateManager_", gi_state_mgr)
    dump_scalar_values("GameInstance.GameInstanceStateManager_", gi_state_mgr, 3, false)
    dump_object_info(writer, "GameInstance.MapChangeManager_", gi_map_mgr)
    dump_scalar_values("GameInstance.MapChangeManager_", gi_map_mgr, 3, false)
    dump_scalar_values("GameInstance.UserDataManager_", gi_user_mgr, 3, true)

    -- ミッションリスタート時のオブジェクト再利用・時刻巻き戻り確認用スナップショット
    writer:write("\n=== Restart Detection Snapshot ===\n")
    writer:write("  addr PlayerPawn:      " .. tostring(get_obj_addr(pawn)) .. "\n")
    writer:write("  addr PlayerController:" .. tostring(get_obj_addr(pc)) .. "\n")
    writer:write("  addr HUD:             " .. tostring(get_obj_addr(hud)) .. "\n")
    writer:write("  addr GameState:       " .. tostring(get_obj_addr(gs)) .. "\n")
    writer:write("  addr GameMode:        " .. tostring(get_obj_addr(gm)) .. "\n")
    writer:write("  addr PhaseTransition: " .. tostring(get_obj_addr(gm_phase_trans)) .. "\n")
    writer:write("  addr MissionConfig:   " .. tostring(get_obj_addr(gm_mission_cfg)) .. "\n")
    if is_valid(gs) then
        local ok_st, swt = pcall(function() return gs:GetServerWorldTimeSeconds() end)
        writer:write("  gs:GetServerWorldTimeSeconds(): " .. tostring(ok_st and swt or "ERR") .. "\n")
    end
    if is_valid(pawn) then
        local world = nil
        pcall(function() world = pawn:GetWorld() end)
        writer:write("  addr World:           " .. tostring(get_obj_addr(world)) .. "\n")
        if is_valid(world) then
            local ok_wt, wt = pcall(function() return world:GetTimeSeconds() end)
            writer:write("  world:GetTimeSeconds():         " .. tostring(ok_wt and wt or "ERR") .. "\n")
        end
    end

    -- GameMode.MissionConfig のサブオブジェクトや値取得用関数も呼んでみる
    if is_valid(gi_state_mgr) then
        writer:write("\n=== GameInstanceStateManager_ Methods ===\n")
        for _, mname in ipairs({ "GetCurrentState", "GetState", "GetGameMode", "GetGameState", "GetPlayMode", "IsFreeFlight", "GetMode" }) do
            local ok_m, mv = pcall(function() return gi_state_mgr[mname](gi_state_mgr) end)
            if ok_m then
                writer:write(string.format("  %s() = %s\n", mname, tostring(mv)))
            end
        end
    end

    -- 残弾・撃墜・警報・単位設定・字幕/無線判定のためのサブオブジェクト＆現在値スナップショット
    if is_valid(pawn) then
        local weapon_act = nil
        local kds = nil
        local missile_ind = nil
        local user_settings = nil
        pcall(function() weapon_act = pawn.PlayerWeaponActivator end)
        pcall(function() kds = pawn.KDS end)
        pcall(function() missile_ind = pawn.MissileIndicator end)
        pcall(function() user_settings = pawn.LocalUserSettings end)
        dump_object_info(writer, "Pawn.PlayerWeaponActivator", weapon_act)
        dump_object_info(writer, "Pawn.KDS", kds)
        dump_object_info(writer, "Pawn.MissileIndicator", missile_ind)
        dump_object_info(writer, "Pawn.LocalUserSettings", user_settings)

        writer:write("\n=== Live Values Snapshot ===\n")
        writer:write("  GetAltitudeMeters: " .. tostring(safe_call_method(pawn, "GetAltitudeMeters", "number")) .. "\n")
        writer:write("  GetSpeedMps:       " .. tostring(safe_call_method(pawn, "GetSpeedMps", "number")) .. "\n")
        writer:write("  GetSpeedKmph:      " .. tostring(safe_call_method(pawn, "GetSpeedKmph", "number")) .. "\n")
        writer:write("  GetHealth:         " .. tostring(safe_call_method(pawn, "GetHealth", "number")) .. "\n")
        writer:write("  GetMaxHealth:      " .. tostring(safe_call_method(pawn, "GetMaxHealth", "number")) .. "\n")
        writer:write("  GetDamagePct:      " .. tostring(safe_call_method(pawn, "GetDamagePercentage", "number")) .. "\n")
        writer:write("  MissileAlertEnum:  " .. tostring(safe_get_prop(pawn, "MissileAlert", "number")) .. "\n")
        writer:write("  AttackedByMain:    " .. tostring(safe_call_method(pawn, "IsAttackedByMainWeapon", "boolean")) .. "\n")
        writer:write("  AttackedBySpecial: " .. tostring(safe_call_method(pawn, "IsAttackedBySpecialWeapon", "boolean")) .. "\n")
        writer:write("  IsOnGround:        " .. tostring(safe_call_method(pawn, "IsOnGround", "boolean")) .. "\n")
        writer:write("  IsAlive:           " .. tostring(safe_call_method(pawn, "IsAlive", "boolean")) .. "\n")
        writer:write("  bIsIGCActor:       " .. tostring(safe_get_prop(pawn, "bIsIGCActor", "boolean")) .. "\n")
        writer:write("  bIsReplayMode:     " .. tostring(safe_get_prop(pawn, "bIsReplayMode", "boolean")) .. "\n")
        writer:write("  bIsInCloud:        " .. tostring(safe_get_prop(pawn, "bIsInCloud", "boolean")) .. "\n")
        writer:write("  bIsInIce:          " .. tostring(safe_get_prop(pawn, "bIsInIce", "boolean")) .. "\n")
        writer:write("  bActivateFlareL:   " .. tostring(safe_get_prop(pawn, "bActivateFlareL", "boolean")) .. "\n")
        writer:write("  bActivateFlareR:   " .. tostring(safe_get_prop(pawn, "bActivateFlareR", "boolean")) .. "\n")
        writer:write("  bEnableMovmentIn:  " .. tostring(safe_get_prop(pawn, "bEnableMovmentInput", "boolean")) .. "\n")
        writer:write("  bEnableWeaponIn:   " .. tostring(safe_get_prop(pawn, "bEnableWeaponInput", "boolean")) .. "\n")
        writer:write("  bEnableCameraIn:   " .. tostring(safe_get_prop(pawn, "bEnableCameraInput", "boolean")) .. "\n")
        local snap_show_hud = nil
        if is_valid(hud) then snap_show_hud = safe_get_prop(hud, "bShowHUD", "boolean") end
        writer:write("  bShowHUD:          " .. tostring(snap_show_hud) .. "\n")
        writer:write("  InputThrottle:     " .. tostring(safe_get_prop(pawn, "InputThrottle", "number")) .. "\n")
        writer:write("  InputBrake:        " .. tostring(safe_get_prop(pawn, "InputBrake", "number")) .. "\n")
        writer:write("  InputPitch:        " .. tostring(safe_get_prop(pawn, "InputPitch", "number")) .. "\n")
        writer:write("  InputRoll:         " .. tostring(safe_get_prop(pawn, "InputRoll", "number")) .. "\n")
        writer:write("  HighGTurn1Btn:     " .. tostring(safe_get_prop(pawn, "bIsHighGTurnSingleButton", "boolean")) .. "\n")

        if is_valid(weapon_act) then
            dump_scalar_values("Pawn.PlayerWeaponActivator", weapon_act, 3, false)
            writer:write("\n=== Weapon Activator Snapshot ===\n")
            writer:write("  MaxFlareCount:     " .. tostring(safe_get_prop(weapon_act, "MaxFlareCount", "number")) .. "\n")
            writer:write("  GetFlareCount():   " .. tostring(safe_call_method(weapon_act, "GetFlareCount", "number")) .. "\n")
            writer:write("  bIsUnarmed:        " .. tostring(safe_get_prop(weapon_act, "bIsUnarmed", "boolean")) .. "\n")
            local ok_wn, wn = pcall(function() return weapon_act:GetWeaponNameString() end)
            writer:write("  GetWeaponName():   " .. tostring(ok_wn and wn or "ERR") .. "\n")
            local ok_wc0, wc0 = pcall(function() return weapon_act:GetWeaponCount() end)
            writer:write("  GetWeaponCount():  " .. tostring(ok_wc0 and wc0 or "ERR") .. "\n")
            for idx = 0, 3 do
                local ok_wc, wc = pcall(function() return weapon_act:GetWeaponCount(idx) end)
                writer:write(string.format("  GetWeaponCount(%d): %s\n", idx, tostring(ok_wc and wc or "ERR")))
                local ok_wi, wi = pcall(function() return weapon_act:GetWeaponNameString(idx) end)
                writer:write(string.format("  GetWeaponName(%d):  %s\n", idx, tostring(ok_wi and wi or "ERR")))
            end
        end

        if is_valid(user_settings) then
            writer:write("\n=== LocalUserSettings Snapshot ===\n")
            -- ① クラスの StructProperty 定義経由で各構造体フィールドを列挙（UE4SS 安定手順）
            local ok_cls, us_cls = pcall(function() return user_settings:GetClass() end)
            if ok_cls and is_valid(us_cls) then
                pcall(function()
                    us_cls:ForEachProperty(function(prop)
                        local sname = ""
                        local ptype = ""
                        pcall(function() sname = prop:GetFName():ToString() end)
                        pcall(function() ptype = prop:GetClass():GetFName():ToString() end)
                        if sname == "LanguageData" or sname == "DisplayData" or sname == "FlightSystemData" then
                            writer:write(string.format("  [StructProp %s] type=%s\n", sname, ptype))
                            local ok_st, st_obj = pcall(function() return user_settings[sname] end)
                            writer:write(string.format("    st_obj ok=%s val=%s\n", tostring(ok_st), tostring(st_obj)))
                            local ok_ps, ps = pcall(function() return prop:GetStruct() end)
                            writer:write(string.format("    prop:GetStruct() ok=%s valid=%s\n", tostring(ok_ps), tostring(ok_ps and is_valid(ps))))
                            if ok_ps and is_valid(ps) then
                                writer:write("    struct=" .. tostring(get_full_name(ps)) .. "\n")
                                pcall(function()
                                    ps:ForEachProperty(function(sp)
                                        local fn = "?"
                                        local ft = "?"
                                        pcall(function() fn = sp:GetFName():ToString() end)
                                        pcall(function() ft = sp:GetClass():GetFName():ToString() end)
                                        local val_str = "N/A"
                                        if ok_st and st_obj ~= nil then
                                            local ok_pv, pv = pcall(function() return st_obj[fn] end)
                                            if ok_pv then
                                                local ok_ts, ts = pcall(function() return pv:ToString() end)
                                                val_str = ok_ts and tostring(ts) or tostring(pv)
                                            else
                                                val_str = "ERR:" .. tostring(pv)
                                            end
                                        end
                                        writer:write(string.format("      %s (%s) = %s\n", fn, ft, val_str))
                                    end)
                                end)
                            end
                        end
                    end)
                end)
            end
            -- ② 直接候補名アクセス確認（LanguageData のよくあるフィールド名）
            local ok_ld, ld = pcall(function() return user_settings.LanguageData end)
            if ok_ld and ld ~= nil then
                writer:write("  [LanguageData Direct Probes]\n")
                local ok_tp, tp = pcall(function() return ld:type() end)
                writer:write("    ld:type() = " .. tostring(ok_tp and tp or "ERR") .. "\n")
                for _, k in ipairs({
                    "TextLanguage", "VoiceLanguage", "AudioLanguage", "SubtitleLanguage",
                    "Language", "DisplayLanguage", "Culture", "Text", "Voice", "Audio", "Subtitle",
                    "eTextLanguage", "eVoiceLanguage", "GameLanguage", "UILanguage"
                }) do
                    local ok_v, v = pcall(function() return ld[k] end)
                    if ok_v and v ~= nil then
                        writer:write(string.format("    %s = %s (%s)\n", k, tostring(v), type(v)))
                    end
                end
            end
            -- ③ SubtitleLanguage の Enum 定義一覧と KismetInternationalizationLibrary の現在言語を確認
            writer:write("  [Language Enum & Culture Probes]\n")
            local function dump_enum_entries(en, label)
                if not is_valid(en) then
                    writer:write("    Enum " .. tostring(label) .. " = (invalid)\n")
                    return
                end
                writer:write("    Enum " .. tostring(label) .. " = " .. tostring(get_full_name(en)) .. "\n")
                local found_any = false

                -- 方法1: RE-UE4SS の ForEachName(function(Name, Value) ... end)
                local ok_fe, err_fe = pcall(function()
                    local count_fe = 0
                    en:ForEachName(function(fname, val)
                        count_fe = count_fe + 1
                        found_any = true
                        local nm = tostring(fname)
                        pcall(function() nm = fname:ToString() end)
                        writer:write(string.format("      [ForEachName #%d] val=%s name=%s\n", count_fe, tostring(val), nm))
                    end)
                    writer:write(string.format("      (ForEachName count=%d)\n", count_fe))
                end)
                if not ok_fe then
                    writer:write("      ForEachName ERR: " .. tostring(err_fe) .. "\n")
                end

                -- 方法2: NumEnums + GetNameByIndex / GetValueByIndex
                if not found_any then
                    local ok_ne, err_ne = pcall(function()
                        local cnt = en:NumEnums()
                        writer:write("      NumEnums() = " .. tostring(cnt) .. "\n")
                        if type(cnt) == "number" and cnt > 0 then
                            for idx = 0, math.min(cnt - 1, 40) do
                                local nm = "?"
                                local vl = "?"
                                local ok_nm, r_nm = pcall(function() return en:GetNameByIndex(idx) end)
                                if ok_nm and r_nm ~= nil then
                                    nm = tostring(r_nm)
                                    pcall(function() nm = r_nm:ToString() end)
                                end
                                local ok_vl, r_vl = pcall(function() return en:GetValueByIndex(idx) end)
                                if ok_vl and r_vl ~= nil then vl = tostring(r_vl) end
                                writer:write(string.format("      [Idx %d] val=%s name=%s\n", idx, vl, nm))
                                found_any = true
                            end
                        end
                    end)
                    if not ok_ne then
                        writer:write("      NumEnums/ByIndex ERR: " .. tostring(err_ne) .. "\n")
                    end
                end

                -- 方法3: GetNameStringByIndex / GetNameByValue / GetEnumName (0..30)
                if not found_any then
                    for _, fn_name in ipairs({ "GetNameStringByIndex", "GetNameByIndex", "GetNameByValue", "GetNameStringByValue", "GetEnumName" }) do
                        local ok_try, first_err = pcall(function()
                            local any_hit = false
                            for idx = 0, 30 do
                                local ok_c, r = pcall(function() return en[fn_name](en, idx) end)
                                if not ok_c then
                                    if idx == 0 then error(r) end
                                    break
                                end
                                local s = nil
                                if r ~= nil then
                                    local ok_ts, ts = pcall(function() return r:ToString() end)
                                    s = ok_ts and tostring(ts) or tostring(r)
                                end
                                if s and s ~= "" and s ~= "None" then
                                    writer:write(string.format("      [%s(%d)] %s\n", fn_name, idx, s))
                                    any_hit = true
                                    found_any = true
                                end
                            end
                            return any_hit
                        end)
                        if not ok_try then
                            writer:write(string.format("      %s ERR: %s\n", fn_name, tostring(first_err)))
                        elseif found_any then
                            break
                        end
                    end
                end

                -- 方法4: GetEnumNameString(idx) や UEnum::Names プロパティ直接参照
                if not found_any then
                    local ok_nm_prop, names_arr = pcall(function() return en.Names end)
                    writer:write("      en.Names ok=" .. tostring(ok_nm_prop) .. " val=" .. tostring(names_arr) .. "\n")
                    if ok_nm_prop and names_arr ~= nil then
                        pcall(function()
                            names_arr:ForEach(function(k, v)
                                writer:write(string.format("      [Names %s] %s\n", tostring(k), tostring(v)))
                                found_any = true
                            end)
                        end)
                    end
                end

                -- もし全部失敗したとき用に、既知のクラス/メタテーブル情報を出力
                if not found_any then
                    writer:write("      (no enum entries retrieved; type=" .. tostring(type(en)) .. ")\n")
                    pcall(function()
                        writer:write("      en:type()=" .. tostring(en:type()) .. "\n")
                    end)
                end
            end

            local dumped_elanguages = false
            if ok_cls and is_valid(us_cls) then
                pcall(function()
                    us_cls:ForEachProperty(function(prop)
                        local sname = ""
                        pcall(function() sname = prop:GetFName():ToString() end)
                        if sname == "LanguageData" then
                            local ok_ps, ps = pcall(function() return prop:GetStruct() end)
                            if ok_ps and is_valid(ps) then
                                ps:ForEachProperty(function(sp)
                                    local fn = ""
                                    pcall(function() fn = sp:GetFName():ToString() end)
                                    if fn == "SubtitleLanguage" then
                                        local ok_e, en = pcall(function() return sp:GetEnum() end)
                                        if ok_e and is_valid(en) then
                                            dump_enum_entries(en, fn)
                                            dumped_elanguages = true
                                        end
                                    end
                                end)
                            end
                        end
                    end)
                end)
            end
            if not dumped_elanguages then
                local ok_s, s_en = pcall(StaticFindObject, "/Script/Live.ELanguages")
                if ok_s and is_valid(s_en) then
                    dump_enum_entries(s_en, "StaticFindObject(/Script/Live.ELanguages)")
                end
            end
            pcall(function()
                local kil = StaticFindObject("/Script/Engine.Default__KismetInternationalizationLibrary")
                if is_valid(kil) then
                    for _, fn in ipairs({ "GetCurrentCulture", "GetCurrentLanguage", "GetCurrentLocale", "GetCurrentAssetGroupCulture" }) do
                        local ok_c, cv = pcall(function() return kil[fn](kil) end)
                        if ok_c then
                            local ok_s, sv = pcall(function() return cv:ToString() end)
                            writer:write(string.format("    KIL.%s() = %s\n", fn, ok_s and tostring(sv) or tostring(cv)))
                        end
                    end
                else
                    writer:write("    KIL invalid\n")
                end
            end)
            if is_valid(gi) then
                local gi_us = nil
                pcall(function() gi_us = gi.LocalUserSettings_ end)
                writer:write(string.format("    addr pawn.LocalUserSettings=%s gi.LocalUserSettings_=%s\n",
                    tostring(get_obj_addr(user_settings)), tostring(get_obj_addr(gi_us))))
                if is_valid(gi_us) then
                    local ok_gl, gld = pcall(function() return gi_us.LanguageData end)
                    if ok_gl and gld ~= nil then
                        writer:write(string.format("    gi.LocalUserSettings_.LanguageData: Voice=%s Sub=%s UI=%s\n",
                            tostring(gld.VoiceLanguage), tostring(gld.SubtitleLanguage), tostring(gld.UILanguage)))
                    end
                end
            end
        end
        if is_valid(gi) then
            local gi_opt = nil
            local gi_us = nil
            pcall(function() gi_opt = gi.GameOptionsManager_ end)
            pcall(function() gi_us = gi.UserSettings_ end)
            dump_object_info(writer, "GameInstance.GameOptionsManager_", gi_opt)
            dump_object_info(writer, "GameInstance.UserSettings_", gi_us)
        end
    end
    if is_valid(hud) then
        local subtitle_w = nil
        local radio_p = nil
        local hud_msg = nil
        local radio_text_w = nil
        local com_window_p = nil
        local com_portrait_p = nil
        pcall(function() subtitle_w = hud.SubtitleWidget end)
        pcall(function() radio_p = hud.CachedRadioPanel end)
        pcall(function() hud_msg = hud.HUDMessageWidget end)
        if is_valid(subtitle_w) then
            pcall(function() radio_text_w = subtitle_w.WBP_HUD_SubWidgets_Parts_RadioText_000 end)
        end
        if is_valid(hud_msg) then
            pcall(function() com_window_p = hud_msg.ComWindowPanel end)
            pcall(function() com_portrait_p = hud_msg.CanvasPanel_ComPortrait end)
        end
        dump_object_info(writer, "HUD.SubtitleWidget", subtitle_w)
        dump_object_info(writer, "HUD.CachedRadioPanel", radio_p)
        dump_object_info(writer, "HUD.HUDMessageWidget", hud_msg)

        writer:write("\n=== HUD Widget Visibility ===\n")
        writer:write("  SubtitleWidget visible: " .. tostring(read_widget_visible(subtitle_w)) .. "\n")
        writer:write("  CachedRadioPanel vis:   " .. tostring(read_widget_visible(radio_p)) .. "\n")
        writer:write("  HUDMessageWidget vis:   " .. tostring(read_widget_visible(hud_msg)) .. "\n")
        writer:write("  RadioTextWidget vis:    " .. tostring(read_widget_visible(radio_text_w)) .. "\n")
        writer:write("  ComWindowPanel vis:     " .. tostring(read_widget_visible(com_window_p)) .. "\n")
        writer:write("  ComPortraitPanel vis:   " .. tostring(read_widget_visible(com_portrait_p)) .. "\n")

        -- ポートレートなし会話の判定候補（RenderOpacity / プロパティ / 子構造）をダンプ
        local msg_radio_text = nil
        local sub_msg_w = nil
        if is_valid(hud_msg) then
            pcall(function() msg_radio_text = hud_msg.WBP_HUD_SubWidgets_Parts_RadioText_000 end)
        end
        if is_valid(subtitle_w) then
            pcall(function() sub_msg_w = subtitle_w.WBP_HUD_Message_000 end)
        end
        local function widget_opacity(w)
            if not is_valid(w) then return "nil" end
            local ok, v = pcall(function() return w:GetRenderOpacity() end)
            return ok and tostring(v) or "ERR"
        end
        local function widget_vis_raw(w)
            if not is_valid(w) then return "nil" end
            local ok, v = pcall(function() return w:GetVisibility() end)
            return ok and tostring(v) or "ERR"
        end
        writer:write("\n=== Radio/Subtitle Opacity & Raw Visibility ===\n")
        writer:write(string.format("  Sub.RadioText: vis=%s op=%s\n", widget_vis_raw(radio_text_w), widget_opacity(radio_text_w)))
        writer:write(string.format("  Msg.RadioText: vis=%s op=%s\n", widget_vis_raw(msg_radio_text), widget_opacity(msg_radio_text)))
        writer:write(string.format("  Sub.Message:   vis=%s op=%s\n", widget_vis_raw(sub_msg_w), widget_opacity(sub_msg_w)))
        writer:write(string.format("  ComWindow:     vis=%s op=%s\n", widget_vis_raw(com_window_p), widget_opacity(com_window_p)))
        writer:write(string.format("  ComPortrait:   vis=%s op=%s\n", widget_vis_raw(com_portrait_p), widget_opacity(com_portrait_p)))

        local function dump_radio_inner(label, rt)
            if not is_valid(rt) then
                writer:write(string.format("  [%s] nil\n", label))
                return
            end
            local rp_i, rb_i, sp_i, st_i = nil, nil, nil, nil
            pcall(function() rp_i = rt.RadioPanel end)
            pcall(function() rb_i = rt.RadioBox end)
            pcall(function() sp_i = rt.SpeakerNameText end)
            pcall(function() st_i = rt.SubTitleMessageText end)
            writer:write(string.format("  [%s] RadioPanel(vis=%s op=%s) RadioBox(vis=%s op=%s)\n",
                label, widget_vis_raw(rp_i), widget_opacity(rp_i), widget_vis_raw(rb_i), widget_opacity(rb_i)))
            writer:write(string.format("  [%s] Speaker(vis=%s txt=%q) SubTitle(vis=%s txt=%q)\n",
                label, widget_vis_raw(sp_i), tostring(read_widget_text(sp_i) or ""), widget_vis_raw(st_i), tostring(read_widget_text(st_i) or "")))
        end
        dump_radio_inner("Sub.RadioText.Inner", radio_text_w)
        dump_radio_inner("Msg.RadioText.Inner", msg_radio_text)
        dump_object_info(writer, "Sub.RadioTextWidget", radio_text_w)
        dump_object_info(writer, "Msg.RadioTextWidget", msg_radio_text)
    end

    local content = table.concat(buf)
    local ok, err = write_probe_dump(config.probe_dump_path, content)
    if not ok then
        log("プローブ出力先を開けません: " .. tostring(err))
        return
    end

    local saved_path = config.probe_dump_path
    if config.probe_archive_dir and config.probe_archive_dir ~= "" then
        local stamp = os.date("%Y%m%d_%H%M%S")
        local tag = sanitize_filename(world_map or get_class_name(pawn) or "dump")
        local archive_path = string.format("%s\\probe_%s_%s.txt", config.probe_archive_dir, stamp, tag)
        local ok_arch = write_probe_dump(archive_path, content)
        if ok_arch then
            saved_path = archive_path
            log("プローブ履歴保存: " .. archive_path)
        end
    end

    log("プローブダンプ完了: " .. saved_path)
    emit_event("probe_completed", { path = saved_path, map = world_map or "" })
end


    run_probe_dump()
end

return M
