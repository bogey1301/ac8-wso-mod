# UE4SS Mod (AC8WsoModCore / AC8WsoModCompanion) を ACE COMBAT 8 の ue4ss\Mods へ配置します
# 注意: 事前に RE-UE4SS (experimental) と EAC 無効化（シングルプレイ専用）を導入してください。
param(
    [string]$GameDir = "D:\SteamLibrary\steamapps\common\ACE COMBAT 8",
    [string]$Version = "",
    [string]$CompanionVersion = "",
    [switch]$Standalone
)

$ErrorActionPreference = "Stop"

$ProjectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Version)) {
    $VersionFile = Join-Path $ProjectRoot "VERSION"
    if (Test-Path $VersionFile) {
        $Version = (Get-Content -Path $VersionFile -Raw -Encoding UTF8).Trim()
    }
}
if ([string]::IsNullOrWhiteSpace($CompanionVersion)) {
    $CompanionVersionFile = Join-Path $ProjectRoot "COMPANION_VERSION"
    if (Test-Path $CompanionVersionFile) {
        $CompanionVersion = (Get-Content -Path $CompanionVersionFile -Raw -Encoding UTF8).Trim()
    } else {
        $CompanionVersion = $Version
    }
}

$SrcModDir = Join-Path $ProjectRoot "ue4ss_mod\AC8WsoModCore"
$Win64Dir = Join-Path $GameDir "Game\Binaries\Win64"
$Ue4ssDir = Join-Path $Win64Dir "ue4ss"
$ModsDir = Join-Path $Ue4ssDir "Mods"
$DstModDir = Join-Path $ModsDir "AC8WsoModCore"

if (-not (Test-Path (Join-Path $Win64Dir "AceCombat8.exe"))) {
    throw "AceCombat8.exe が見つかりません: $Win64Dir"
}

if (-not (Test-Path (Join-Path $Win64Dir "dwmapi.dll")) -and -not (Test-Path (Join-Path $Ue4ssDir "UE4SS.dll"))) {
    Write-Warning "UE4SS 本体 (dwmapi.dll / UE4SS.dll) がまだ見つかりません。"
    Write-Warning "先に RE-UE4SS (experimental) を導入してください。"
}

$DstCompDir = Join-Path $ModsDir "AC8WsoModCompanion"

if ($Standalone) {
    & (Join-Path $PSScriptRoot "package-mod.ps1") -Version $Version -CompanionVersion $CompanionVersion
    $DistRoot = Join-Path $ProjectRoot "dist"
    $CoreZip = Join-Path $DistRoot "AC8WsoMod-Core-v$Version.zip"
    $CompanionZip = Join-Path $DistRoot "AC8WsoMod-Companion-v$CompanionVersion.zip"
    $TempExpand = Join-Path $DistRoot "_tmp_install"

    try {
        if (Test-Path $TempExpand) { Remove-Item -Path $TempExpand -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $TempExpand, $DstModDir, $DstCompDir | Out-Null

        # ACE8 Mod Launcher と同じく AC8WsoModCore / AC8WsoModCompanion の 2 フォルダへ分離配置
        Expand-Archive -Path $CoreZip -DestinationPath $TempExpand -Force
        Expand-Archive -Path $CompanionZip -DestinationPath $TempExpand -Force
        Copy-Item -Path (Join-Path $TempExpand "AC8WsoModCore\*") -Destination $DstModDir -Recurse -Force
        Copy-Item -Path (Join-Path $TempExpand "AC8WsoModCompanion\*") -Destination $DstCompDir -Recurse -Force
    } finally {
        if (Test-Path $TempExpand) { Remove-Item -Path $TempExpand -Recurse -Force }
    }
} else {
    New-Item -ItemType Directory -Force -Path $DstModDir | Out-Null
    Copy-Item -Path (Join-Path $SrcModDir "*") -Destination $DstModDir -Recurse -Force
}

# enabled.txt 方式の UE4SS (v3.0.1 experimental 等) 向けに有効化ファイルを確実に配置
foreach ($dir in @($DstModDir, $(if ($Standalone) { $DstCompDir } else { $null }))) {
    if (-not $dir) { continue }
    $EnabledTxt = Join-Path $dir "enabled.txt"
    if (-not (Test-Path $EnabledTxt)) {
        New-Item -ItemType File -Force -Path $EnabledTxt | Out-Null
    }
    Write-Host "enabled.txt を確認しました: $EnabledTxt"
}

# mods.txt が存在する環境ではエントリを追記（未登録時のみ）
$ModsTxt = Join-Path $ModsDir "mods.txt"
if (Test-Path $ModsTxt) {
    $modNames = if ($Standalone) { @("AC8WsoModCore", "AC8WsoModCompanion") } else { @("AC8WsoModCore") }
    foreach ($name in $modNames) {
        $Content = Get-Content -Path $ModsTxt -Raw -Encoding UTF8
        $Entry = "$name : 1"
        if ($Content -notmatch "(?m)^\s*$name\s*:") {
            Add-Content -Path $ModsTxt -Value "`r`n$Entry" -Encoding UTF8
            Write-Host "mods.txt に追記しました: $Entry"
        } else {
            Write-Host "mods.txt にはすでに $name のエントリがあります。"
        }
    }
}

Write-Host "Mod 配置完了: $DstModDir"
if ($Standalone) { Write-Host "Companion 配置完了: $DstCompDir" }
