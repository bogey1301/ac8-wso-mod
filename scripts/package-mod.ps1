# Nexus Mods / ACE8 Mod Launcher 配布用の単一 MOD フォルダと ZIP を生成します
# 出力先:
#   dist\AC8WsoMod\
#   dist\AC8WsoMod-v<Version>.zip
param(
    [string]$Version = "",
    [switch]$KeepDebug
)

$ErrorActionPreference = "Stop"

$ProjectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Version)) {
    $VersionFile = Join-Path $ProjectRoot "VERSION"
    if (-not (Test-Path $VersionFile)) {
        throw "VERSION ファイルが見つかりません: $VersionFile"
    }
    $Version = (Get-Content -Path $VersionFile -Raw -Encoding UTF8).Trim()
}

$CompanionExe = Join-Path $ProjectRoot "bin\AC8WsoCompanion.exe"
$LauncherDll = Join-Path $ProjectRoot "bin\AC8WsoLauncher.dll"

# 未ビルドなら自動でビルド
if (-not (Test-Path $CompanionExe) -or -not (Test-Path $LauncherDll)) {
    & (Join-Path $PSScriptRoot "build-companion.ps1")
}

$DistRoot = Join-Path $ProjectRoot "dist"
$PkgDir = Join-Path $DistRoot "AC8WsoMod"
$ZipPath = Join-Path $DistRoot "AC8WsoMod-v$Version.zip"

if (Test-Path $PkgDir) {
    Remove-Item -Path $PkgDir -Recurse -Force
}
if (Test-Path $ZipPath) {
    Remove-Item -Path $ZipPath -Force
}

$ScriptsDst = Join-Path $PkgDir "Scripts"
$CompanionDst = Join-Path $PkgDir "companion"
$ConfigDst = Join-Path $CompanionDst "config"
$AudioDst = Join-Path $CompanionDst "audio"
$RuntimeDst = Join-Path $CompanionDst "runtime"
$ProbesDst = Join-Path $RuntimeDst "probes"

New-Item -ItemType Directory -Force -Path $ScriptsDst, $ConfigDst, $AudioDst, $RuntimeDst, $ProbesDst | Out-Null

# UE4SS Mod 本体（enabled.txt + Scripts + README 日英）
New-Item -ItemType File -Force -Path (Join-Path $PkgDir "enabled.txt") | Out-Null
Copy-Item -Path (Join-Path $ProjectRoot "ue4ss_mod\AC8WsoMod\Scripts\*") -Destination $ScriptsDst -Recurse -Force
foreach ($readme in @("README.md", "README.en.md")) {
    $readmeSrc = Join-Path $ProjectRoot $readme
    if (Test-Path $readmeSrc) {
        Copy-Item -Path $readmeSrc -Destination (Join-Path $PkgDir $readme) -Force
    }
}

# config.lua に VERSION を反映し、公開用パッケージではデバッグ機能・probe.lua を無効化/除外（-KeepDebug 指定時は維持）
$ConfigLuaPath = Join-Path $ScriptsDst "config.lua"
$LuaText = Get-Content -Path $ConfigLuaPath -Raw -Encoding UTF8
$LuaText = $LuaText -replace '(?m)^(\s*mod_version\s*=\s*)"[^"]*"', "`${1}`"$Version`""
if (-not $KeepDebug) {
    $LuaText = $LuaText -replace '(?m)^(\s*debug_log\s*=\s*)true', '${1}false'
    $LuaText = $LuaText -replace '(?m)^(\s*probe_hotkey_enabled\s*=\s*)true', '${1}false'
    $ProbeLuaDst = Join-Path $ScriptsDst "probe.lua"
    if (Test-Path $ProbeLuaDst) {
        Remove-Item -Path $ProbeLuaDst -Force
    }
    Write-Host "公開設定を適用しました: debug_log = false, probe_hotkey_enabled = false, probe.lua 除外 (v$Version)"
}
Set-Content -Path $ConfigLuaPath -Value $LuaText -Encoding UTF8 -NoNewline

# コンパニオン単一バイナリ + 無コンソール起動ヘルパー + 設定 + 音声
Copy-Item -Path $CompanionExe -Destination (Join-Path $CompanionDst "AC8WsoCompanion.exe") -Force
Copy-Item -Path $LauncherDll -Destination (Join-Path $CompanionDst "AC8WsoLauncher.dll") -Force
Copy-Item -Path (Join-Path $ProjectRoot "config\*.json") -Destination $ConfigDst -Force
if (Test-Path (Join-Path $ProjectRoot "audio")) {
    Copy-Item -Path (Join-Path $ProjectRoot "audio\*") -Destination $AudioDst -Recurse -Force
}

# 配布用 config/app.json は相対パス ./runtime/events.jsonl を確実に設定
$AppJsonPath = Join-Path $ConfigDst "app.json"
$AppJson = Get-Content -Path $AppJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
$AppJson.ipc.eventFilePath = "./runtime/events.jsonl"
$AppJson | ConvertTo-Json -Depth 10 | Set-Content -Path $AppJsonPath -Encoding UTF8

Compress-Archive -Path $PkgDir -DestinationPath $ZipPath -Force

$ZipSizeKb = [Math]::Round((Get-Item $ZipPath).Length / 1KB, 1)
Write-Host "パッケージフォルダ: $PkgDir"
Write-Host "配布用 ZIP 作成完了: $ZipPath (${ZipSizeKb} KB)"
