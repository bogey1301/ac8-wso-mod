# UE4SS Mod (AC8WsoMod) を ACE COMBAT 8 の ue4ss\Mods へ配置します
# 注意: 事前に RE-UE4SS (experimental) と EAC 無効化（シングルプレイ専用）を導入してください。
param(
    [string]$GameDir = "D:\SteamLibrary\steamapps\common\ACE COMBAT 8",
    [switch]$Standalone
)

$ErrorActionPreference = "Stop"

$ProjectRoot = Split-Path -Parent $PSScriptRoot
$SrcModDir = Join-Path $ProjectRoot "ue4ss_mod\AC8WsoMod"
$Win64Dir = Join-Path $GameDir "Game\Binaries\Win64"
$Ue4ssDir = Join-Path $Win64Dir "ue4ss"
$ModsDir = Join-Path $Ue4ssDir "Mods"
$DstModDir = Join-Path $ModsDir "AC8WsoMod"

if (-not (Test-Path (Join-Path $Win64Dir "AceCombat8.exe"))) {
    throw "AceCombat8.exe が見つかりません: $Win64Dir"
}

if (-not (Test-Path (Join-Path $Win64Dir "dwmapi.dll")) -and -not (Test-Path (Join-Path $Ue4ssDir "UE4SS.dll"))) {
    Write-Warning "UE4SS 本体 (dwmapi.dll / UE4SS.dll) がまだ見つかりません。"
    Write-Warning "先に docs/ue4ss-setup.md の手順で RE-UE4SS (experimental) を導入してください。"
}

if ($Standalone) {
    & (Join-Path $PSScriptRoot "package-mod.ps1")
    $PkgDir = Join-Path $ProjectRoot "dist\AC8WsoMod"
    $DstModDir = Join-Path $ModsDir "AC8WsoMod"
    New-Item -ItemType Directory -Force -Path $DstModDir | Out-Null
    Copy-Item -Path (Join-Path $PkgDir "*") -Destination $DstModDir -Recurse -Force
} else {
    New-Item -ItemType Directory -Force -Path $DstModDir | Out-Null
    Copy-Item -Path (Join-Path $SrcModDir "*") -Destination $DstModDir -Recurse -Force
}

# enabled.txt 方式の UE4SS (v3.0.1 experimental 等) 向けに有効化ファイルを確実に配置
$EnabledTxt = Join-Path $DstModDir "enabled.txt"
if (-not (Test-Path $EnabledTxt)) {
    New-Item -ItemType File -Force -Path $EnabledTxt | Out-Null
}
Write-Host "enabled.txt を確認しました: $EnabledTxt"

# mods.txt が存在する環境では AC8WsoMod : 1 を追記（未登録時のみ）
$ModsTxt = Join-Path $ModsDir "mods.txt"
$Entry = "AC8WsoMod : 1"
if (Test-Path $ModsTxt) {
    $Content = Get-Content -Path $ModsTxt -Raw -Encoding UTF8
    if ($Content -notmatch "(?m)^\s*AC8WsoMod\s*:") {
        Add-Content -Path $ModsTxt -Value "`r`n$Entry" -Encoding UTF8
        Write-Host "mods.txt に追記しました: $Entry"
    } else {
        Write-Host "mods.txt にはすでに AC8WsoMod のエントリがあります。"
    }
}

Write-Host "Mod 配置完了: $DstModDir"
