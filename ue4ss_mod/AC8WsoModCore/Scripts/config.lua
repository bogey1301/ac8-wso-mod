-- ACE COMBAT 8 WSO Telemetry Mod 設定ファイル
-- 実機の F8 プローブ結果（runtime/probe_dump.txt）に合わせて
-- telemetry_fields や hook_functions を調整してください。

return {
    -- 同梱版 (companion\AC8WsoCompanion.exe) が存在する場合、main.lua が自動的に
    -- companion\runtime\ 配下へ切り替え、ゲーム起動時にコンパニオンアプリを自動起動します。
    auto_launch_companion = true,

    -- バージョン番号（package-mod.ps1 がルート VERSION から自動反映）
    mod_version = "0.1.0",

    -- 外部WSOアプリが監視する JSONL ファイル（通常は setup_portable_companion が companion\runtime\ へ自動設定）
    event_file_path = [[.\runtime\events.jsonl]],
    -- F8 プローブダンプの出力先（最新ファイル）
    probe_dump_path = [[.\runtime\probe_dump.txt]],
    -- F8 プローブダンプの履歴保存ディレクトリ（上書き防止）
    probe_archive_dir = [[.\runtime\probes]],

    -- テレメトリ更新間隔（ミリ秒）。100ms = 10Hz（GameThread 負荷と低遅延のバランス）
    poll_interval_ms = 100,

    -- ハートビート送信間隔（ミリ秒）。外部アプリ側で生存確認に使用
    heartbeat_interval_ms = 3000,

    -- しきい値設定（実機の単位に合わせて調整）
    thresholds = {
        high_g = 7.5,                    -- 高Gイベント発生 G
        require_high_g_turn_input = true,-- true: InputThrottle & InputBrake が両方 >= min のハイGターン中のみ
        high_g_brake_min = 0.5,          -- ハイGターン判定に使う InputBrake しきい値（実機: 0.0 / 1.0）
        high_g_throttle_min = 0.5,       -- ハイGターン判定に使う InputThrottle しきい値（実機: 0.0 / 1.0）
        low_altitude_m = 120.0,          -- 低高度警報（メートル / 海抜フォールバック有効時のみ使用）
        low_altitude_arm_m = 150.0,      -- 一度この高度以上に上がってから海抜低高度警報を有効化（開始100m誤爆防止）
        use_hud_pull_up = true,          -- true: HUD の "PULL UP" 表示を対地接近警報（low_altitude）として直接検出（山岳・ピッチダウン完全連動）
        low_altitude_use_sea_level_fallback = false, -- true: 海抜 low_altitude_m 未満でも併用発火させる
        low_ammo_ratio = 0.2,            -- 残弾低下（20%以下）
        low_flare_ratio = 0.25,          -- フレア残量低下（25%以下、最大8発なら残り2発以下）
        stall_speed_mps = 75.0,          -- 失速警報フォールバック（m/s ≒ 270km/h 未満で空中）
        psm_suppress_enabled = true,     -- ポストストールマニューバ(PSM)中は失速警報を抑止
        psm_suppress_ms = 3000,          -- ハイG/PSM入力(Throttle+Brake)検知後の抑止猶予（ミリ秒）
        psm_aoa_deg = 30.0,              -- 大迎角(機首方向と進行方向の角度差)でPSM姿勢と判定するしきい値
        psm_aoa_grace_ms = 1500,         -- 大迎角解除後の抑止猶予（ミリ秒）
        missile_alert_min_enum = 2,      -- ミサイル警報として扱う MissileAlert enum の最小値（0=なし, 1=WARNING/ロックオン, 2以上=ミサイル接近）
    },

    -- ミッション開始直後 / インゲームカットシーン明けの無音グレース時間（ミリ秒）
    mission_start_grace_ms = 5000,
    post_cutscene_grace_ms = 4000,

    -- 操縦入力が無効（bEnableMovmentInput == false）な間をインゲームカットシーンとして除外する
    exclude_when_input_disabled = true,

    -- 空中給油・離着陸・発着艦シーケンスの除外設定
    -- （実測: 空中給油中は bEnableWeaponInput == false、通常戦闘中は常に true）
    exclude_when_weapon_disabled = true,
    exclude_when_landing_gear_down = true,
    gear_down_min = 0.05,

    -- フレア押下後に残数減少を確認する待ち時間（ミリ秒）
    -- 変化がなく残数が1以上なら「左右リロード中」と判定して flare_reloading を発火
    flare_reloading_check_delay_ms = 350,

    -- Pawn / 関連コンポーネントから検索するプロパティ名候補（先頭優先）
    -- ※ AC8 実機 (LivePlayerPlane / LiveGameObject) では GetAltitudeMeters / GetSpeedMps /
    --    GetHealth / GetMaxHealth / MissileAlert / IsAttackedByMainWeapon 等を main.lua で直接呼び出します。
    telemetry_fields = {
        altitude = { "Altitude", "CurrentAltitude", "AltitudeMeters", "Alt" },
        speed = { "AirSpeed", "CurrentSpeed", "SpeedMps", "TrueAirSpeed" }, -- ※ LiveGameObject.Speed は cm/s のため直接使わない
        mach = { "MachNumber", "Mach", "CurrentMach" },
        g_force = { "GForce", "CurrentGForce", "LoadFactor", "CurrentG", "GLoad" },
        hp = { "Health", "CurrentHealth", "HP", "CurrentHP", "Armor", "Integrity" },
        max_hp = { "MaxHealth", "MaxHP", "MaxArmor", "MaxIntegrity" },
        stall = { "bIsStalling", "IsStalling", "bStall", "bStallWarning", "StallWarning" },
        missile_alert = { "bMissileWarning", "bMissileAlert", "IsMissileLocked", "bIncomingMissile", "bIsTargetedByMissile" },
        ammo = { "StandardMissileCount", "MissileCount", "CurrentAmmo", "AmmoCount" },
        max_ammo = { "MaxStandardMissileCount", "MaxMissileCount", "MaxAmmo", "MaxAmmoCount" },
        kill_count = { "KillCount", "ScoreKills", "DestroyedCount", "EnemyKillCount" },
        -- 他キャラの無線・セリフ再生中フラグ候補（HUD / GameState / PlayerController / Pawn の順に探索）
        dialogue_playing = {
            "bIsRadioPlaying",
            "bIsDialoguePlaying",
            "bIsVoicePlaying",
            "bPlayingRadio",
            "IsRadioTalking",
            "bIsSubtitleVisible",
            "bSubtitleVisible",
            "bHasActiveDialogue",
        },
        -- 除外判定用（プロローグ / エンディング・エンドロール / カットシーン / ミッション14 等）
        mission_id = {
            "MissionID",
            "MissionId",
            "MissionName",
            "CurrentMission",
            "CurrentMissionName",
            "MapName",
            "StageName",
            "LevelName",
        },
        cutscene = {
            "bIsInCutscene",
            "bInCutscene",
            "bIsCutscenePlaying",
            "bPlayingCutscene",
            "bIsMoviePlaying",
            "bIsInDemo",
            "bIsSequencePlaying",
        },
        player_is_wso = {
            "bIsPlayerWSO",
            "bPlayerIsWSO",
            "bIsBackseater",
            "bIsWSOMode",
        },
    },

    -- オプション: UFunction フック候補（存在する関数だけ自動で Hook します）
    -- 例: { path = "/Game/.../BP_PlayerPlane_C:OnDamage", event = "damage_taken" }
    -- 例: { path = "/Game/.../WBP_Radio:Show", event = "dialogue_state", active = true }
    -- 例: { path = "/Game/.../WBP_Radio:Hide", event = "dialogue_state", active = false }
    -- 例: { path = "/Game/.../BP_CutsceneManager:Start", event = "context_changed", cutscene = true }
    -- 例: { path = "/Game/.../BP_CutsceneManager:End", event = "context_changed", cutscene = false }
    hooks = {},

    -- デバッグログを UE4SS コンソールへ出すか
    debug_log = true,

    -- テスト送信・プローブのホットキー
    probe_hotkey_enabled = true,
}
