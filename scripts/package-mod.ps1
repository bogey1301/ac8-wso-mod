# Nexus Mods / ACE8 Mod Launcher 配布用の 2 ファイル構成 ZIP を生成します
# 出力先:
#   dist\AC8WsoMod-Companion-v<CompanionVersion>.zip  (ルート: AC8WsoModCompanion/、Launcher 認識用スタブ + .exe / .dll)
#   dist\AC8WsoMod-Core-v<Version>.zip                (ルート: AC8WsoModCore/、.exe / .dll 不含・Lua スクリプト/設定/音声/字幕)
param(
    [string]$Version = "",
    [string]$CompanionVersion = "",
    [switch]$CompanionOnly,
    [switch]$CoreOnly,
    [switch]$KeepDebug
)

$ErrorActionPreference = "Stop"

if ($CompanionOnly -and $CoreOnly) {
    throw "-CompanionOnly と -CoreOnly は同時に指定できません。"
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$ProjectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Version)) {
    $VersionFile = Join-Path $ProjectRoot "VERSION"
    if (-not (Test-Path $VersionFile)) {
        throw "VERSION ファイルが見つかりません: $VersionFile"
    }
    $Version = (Get-Content -Path $VersionFile -Raw -Encoding UTF8).Trim()
}
if ([string]::IsNullOrWhiteSpace($CompanionVersion)) {
    $CompanionVersionFile = Join-Path $ProjectRoot "COMPANION_VERSION"
    if (Test-Path $CompanionVersionFile) {
        $CompanionVersion = (Get-Content -Path $CompanionVersionFile -Raw -Encoding UTF8).Trim()
    } else {
        $CompanionVersion = $Version
    }
}

$BuildCompanion = -not $CoreOnly
$BuildCore = -not $CompanionOnly

$DistRoot = Join-Path $ProjectRoot "dist"
New-Item -ItemType Directory -Force -Path $DistRoot | Out-Null

$CompanionStage = Join-Path $DistRoot "_staging_companion"
$CoreStage = Join-Path $DistRoot "_staging_core"
$CompanionZipPath = Join-Path $DistRoot "AC8WsoMod-Companion-v$CompanionVersion.zip"
$CoreZipPath = Join-Path $DistRoot "AC8WsoMod-Core-v$Version.zip"

function New-PosixZipFromDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDir,
        [Parameter(Mandatory = $true)][string]$ZipFile,
        [string]$RootPrefix = ""
    )
    if (Test-Path $ZipFile) { Remove-Item -Path $ZipFile -Force }
    $srcFull = [System.IO.Path]::GetFullPath($SourceDir).TrimEnd('\', '/')
    $archive = [System.IO.Compression.ZipFile]::Open($ZipFile, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        # PowerShell 5.1 の Compress-Archive は '\' 区切り＆末尾 '\' のディレクトリエントリを作るため、
        # ZIP 仕様準拠の '/' 区切り・ファイルエントリのみで格納する（Go archive/zip 等の is a directory エラー防止）
        $files = Get-ChildItem -Path $srcFull -File -Recurse | Sort-Object FullName
        foreach ($file in $files) {
            $rel = $file.FullName.Substring($srcFull.Length + 1) -replace '\\', '/'
            $entryName = if ([string]::IsNullOrEmpty($RootPrefix)) { $rel } else { ($RootPrefix.TrimEnd('/') + '/' + $rel) }
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,
                $file.FullName,
                $entryName,
                [System.IO.Compression.CompressionLevel]::Optimal
            ) | Out-Null
        }
    } finally {
        $archive.Dispose()
    }
}

function Assert-PosixZipEntries {
    param([string]$ZipFile)
    $archive = [System.IO.Compression.ZipFile]::OpenRead($ZipFile)
    try {
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName.Contains('\')) {
                throw "ZIP エントリにバックスラッシュ '\' が含まれています: $($entry.FullName)"
            }
            if ([string]::IsNullOrEmpty($entry.Name) -or $entry.FullName.EndsWith('/')) {
                throw "ZIP エントリに不要なディレクトリエントリが含まれています: $($entry.FullName)"
            }
        }
    } finally {
        $archive.Dispose()
    }
}

function Get-ZipEntryNames {
    param([string]$ZipFile)
    $archive = [System.IO.Compression.ZipFile]::OpenRead($ZipFile)
    try {
        $names = @()
        foreach ($entry in $archive.Entries) {
            if (-not [string]::IsNullOrEmpty($entry.Name)) {
                $names += ($entry.FullName -replace '\\', '/')
            }
        }
        return $names
    } finally {
        $archive.Dispose()
    }
}

try {
    # ------------------------------------------------------------
    # 1. Companion パッケージ (AC8WsoModCompanion: .exe / .dll + ACE8 Mod Launcher 認識用スタブ)
    # ------------------------------------------------------------
    if ($BuildCompanion) {
        $CompanionExe = Join-Path $ProjectRoot "bin\AC8WsoCompanion.exe"
        $LauncherDll = Join-Path $ProjectRoot "bin\AC8WsoLauncher.dll"
        $CompanionStubDir = Join-Path $ProjectRoot "ue4ss_mod\AC8WsoModCompanion"

        # 未ビルドなら自動でビルド
        if (-not (Test-Path $CompanionExe) -or -not (Test-Path $LauncherDll)) {
            & (Join-Path $PSScriptRoot "build-companion.ps1")
        }

        if (Test-Path $CompanionStage) { Remove-Item -Path $CompanionStage -Recurse -Force }
        if (Test-Path $CompanionZipPath) { Remove-Item -Path $CompanionZipPath -Force }

        $CompanionPkgDir = Join-Path $CompanionStage "AC8WsoModCompanion"
        $CompanionScriptsDst = Join-Path $CompanionPkgDir "Scripts"
        $CompanionBinDst = Join-Path $CompanionPkgDir "companion"
        New-Item -ItemType Directory -Force -Path $CompanionScriptsDst, $CompanionBinDst | Out-Null

        # ACE8 Mod Launcher 認識用（enabled.txt + 最小スタブ Scripts\main.lua）
        Copy-Item -Path (Join-Path $CompanionStubDir "enabled.txt") -Destination (Join-Path $CompanionPkgDir "enabled.txt") -Force
        Copy-Item -Path (Join-Path $CompanionStubDir "Scripts\main.lua") -Destination (Join-Path $CompanionScriptsDst "main.lua") -Force
        Copy-Item -Path $CompanionExe -Destination (Join-Path $CompanionBinDst "AC8WsoCompanion.exe") -Force
        Copy-Item -Path $LauncherDll -Destination (Join-Path $CompanionBinDst "AC8WsoLauncher.dll") -Force

        New-PosixZipFromDirectory -SourceDir $CompanionPkgDir -ZipFile $CompanionZipPath -RootPrefix "AC8WsoModCompanion"
        Assert-PosixZipEntries -ZipFile $CompanionZipPath

        # 中身監査: 想定した 4 ファイルのみであること
        $compEntries = @(Get-ZipEntryNames -ZipFile $CompanionZipPath)
        $expectedComp = @(
            "AC8WsoModCompanion/enabled.txt",
            "AC8WsoModCompanion/Scripts/main.lua",
            "AC8WsoModCompanion/companion/AC8WsoCompanion.exe",
            "AC8WsoModCompanion/companion/AC8WsoLauncher.dll"
        )
        $unexpectedComp = @($compEntries | Where-Object { $expectedComp -notcontains $_ })
        if ($unexpectedComp.Count -gt 0 -or $compEntries.Count -ne $expectedComp.Count) {
            throw "Companion ZIP の内容が想定外です: $($compEntries -join ', ')"
        }

        $CompSizeKb = [Math]::Round((Get-Item $CompanionZipPath).Length / 1KB, 1)
        Write-Host "Companion ZIP 作成完了: $CompanionZipPath (${CompSizeKb} KB / $($compEntries.Count) files)"
    }

    # ------------------------------------------------------------
    # 2. Core パッケージ (AC8WsoModCore: Lua スクリプト・設定・音声・字幕 / .exe・.dll を一切含まない)
    # ------------------------------------------------------------
    if ($BuildCore) {
        if (Test-Path $CoreStage) { Remove-Item -Path $CoreStage -Recurse -Force }
        if (Test-Path $CoreZipPath) { Remove-Item -Path $CoreZipPath -Force }

        $CorePkgDir = Join-Path $CoreStage "AC8WsoModCore"
        $ScriptsDst = Join-Path $CorePkgDir "Scripts"
        $CompanionDst = Join-Path $CorePkgDir "companion"
        $ConfigDst = Join-Path $CompanionDst "config"
        $AudioDst = Join-Path $CompanionDst "audio"
        $SubtitlesDst = Join-Path $CompanionDst "subtitles"
        $RuntimeDst = Join-Path $CompanionDst "runtime"
        $ProbesDst = Join-Path $RuntimeDst "probes"

        New-Item -ItemType Directory -Force -Path $ScriptsDst, $ConfigDst, $AudioDst, $SubtitlesDst, $RuntimeDst, $ProbesDst | Out-Null

        # UE4SS Mod 本体（enabled.txt + Scripts + README 日英）
        New-Item -ItemType File -Force -Path (Join-Path $CorePkgDir "enabled.txt") | Out-Null
        Copy-Item -Path (Join-Path $ProjectRoot "ue4ss_mod\AC8WsoModCore\Scripts\*") -Destination $ScriptsDst -Recurse -Force
        foreach ($readme in @("README.md", "README.en.md")) {
            $readmeSrc = Join-Path $ProjectRoot $readme
            if (Test-Path $readmeSrc) {
                Copy-Item -Path $readmeSrc -Destination (Join-Path $CorePkgDir $readme) -Force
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

        # 設定・音声・字幕（.exe / .dll は含めない）
        Copy-Item -Path (Join-Path $ProjectRoot "config\*.json") -Destination $ConfigDst -Force
        if (Test-Path (Join-Path $ProjectRoot "audio")) {
            Copy-Item -Path (Join-Path $ProjectRoot "audio\*") -Destination $AudioDst -Recurse -Force
        }
        if (Test-Path (Join-Path $ProjectRoot "subtitles")) {
            Copy-Item -Path (Join-Path $ProjectRoot "subtitles\*") -Destination $SubtitlesDst -Recurse -Force
        }

        # 配布用 config/app.json は相対パス ./runtime/events.jsonl を確実に設定
        $AppJsonPath = Join-Path $ConfigDst "app.json"
        $AppJson = Get-Content -Path $AppJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $AppJson.ipc.eventFilePath = "./runtime/events.jsonl"
        $AppJson | ConvertTo-Json -Depth 10 | Set-Content -Path $AppJsonPath -Encoding UTF8

        New-PosixZipFromDirectory -SourceDir $CorePkgDir -ZipFile $CoreZipPath -RootPrefix "AC8WsoModCore"
        Assert-PosixZipEntries -ZipFile $CoreZipPath

        # 中身監査: 実行ファイル・バイナリ・公開時の probe.lua が含まれていないことを保証
        $coreEntries = @(Get-ZipEntryNames -ZipFile $CoreZipPath)
        $forbiddenBin = @($coreEntries | Where-Object { $_ -match '\.(exe|dll|lib|obj|pdb|bat|cmd|ps1|sh)$' })
        if ($forbiddenBin.Count -gt 0) {
            throw "Core ZIP に禁止拡張子のファイルが含まれています: $($forbiddenBin -join ', ')"
        }
        if (-not $KeepDebug) {
            $probeHits = @($coreEntries | Where-Object { $_ -match '/probe\.lua$' })
            if ($probeHits.Count -gt 0) {
                throw "公開用 Core ZIP に probe.lua が含まれています: $($probeHits -join ', ')"
            }
        }

        $CoreSizeKb = [Math]::Round((Get-Item $CoreZipPath).Length / 1KB, 1)
        Write-Host "Core ZIP 作成完了: $CoreZipPath (${CoreSizeKb} KB / $($coreEntries.Count) files / 実行ファイル 0 件)"
    }
} finally {
    # 一時ステージングフォルダは必ず掃除
    if (Test-Path $CompanionStage) { Remove-Item -Path $CompanionStage -Recurse -Force }
    if (Test-Path $CoreStage) { Remove-Item -Path $CoreStage -Recurse -Force }
}
