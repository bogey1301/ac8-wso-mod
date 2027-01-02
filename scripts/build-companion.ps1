# Windows 標準 csc.exe で単一バイナリ版 WSO コンパニオンアプリ (AC8WsoCompanion.exe) と
# 無コンソール起動ヘルパー (AC8WsoLauncher.dll) をビルドします。
# 外部依存・Node.js 不要（Nexus Mods 配布用）。
$ErrorActionPreference = "Stop"

$ProjectRoot = Split-Path -Parent $PSScriptRoot
$VersionFile = Join-Path $ProjectRoot "COMPANION_VERSION"
if (-not (Test-Path $VersionFile)) {
    throw "COMPANION_VERSION ファイルが見つかりません: $VersionFile"
}
$Version = (Get-Content -Path $VersionFile -Raw -Encoding UTF8).Trim()
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "COMPANION_VERSION ファイルが空です: $VersionFile"
}

# 4要素バージョン (例: 0.1.0 -> 0.1.0.0) を生成
$NumericCore = ($Version -split '[-+]')[0]
$VerParts = @($NumericCore -split '\.' | Where-Object { $_ -match '^\d+$' } | ForEach-Object { [int]$_ })
while ($VerParts.Count -lt 4) { $VerParts += 0 }
$VerParts = $VerParts[0..3]
$Version4 = ($VerParts -join '.')
$Version4Comma = ($VerParts -join ',')

$SourceDir = Join-Path $ProjectRoot "native\Companion"
$BuildInfoPath = Join-Path $SourceDir "BuildInfo.cs"
$BuildInfoContent = @"
// このファイルは scripts/build-companion.ps1 がルート COMPANION_VERSION から自動生成します
using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("ACE COMBAT 8 WSO Companion")]
[assembly: AssemblyDescription("WSO voice and subtitle overlay companion app for ACE COMBAT 8 (unofficial fan-made mod)")]
[assembly: AssemblyConfiguration("Release")]
[assembly: AssemblyCompany("AC8 WSO Mod (Unofficial Fan-Made)")]
[assembly: AssemblyProduct("ACE COMBAT 8 WSO Companion")]
[assembly: AssemblyCopyright("Unofficial fan-made mod")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]
[assembly: ComVisible(false)]
[assembly: AssemblyVersion("$Version4")]
[assembly: AssemblyFileVersion("$Version4")]
[assembly: AssemblyInformationalVersion("$Version")]

namespace AC8WsoCompanion
{
    internal static class BuildInfo
    {
        public const string Version = "$Version";
    }
}
"@
Set-Content -Path $BuildInfoPath -Value $BuildInfoContent -Encoding UTF8

$Sources = Get-ChildItem -Path $SourceDir -Filter "*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }
if (-not $Sources -or $Sources.Count -eq 0) {
    throw "コンパイル対象の C# ソースが見つかりません: $SourceDir"
}

$BinDir = Join-Path $ProjectRoot "bin"
$Output = Join-Path $BinDir "AC8WsoCompanion.exe"

$Csc = Get-ChildItem "C:\Windows\Microsoft.NET\Framework64\v4*" -Filter "csc.exe" -Recurse |
    Sort-Object FullName -Descending |
    Select-Object -First 1

if (-not $Csc) {
    throw "csc.exe が見つかりませんでした。"
}

New-Item -ItemType Directory -Force -Path $BinDir | Out-Null

Write-Host "ビルド中: AC8WsoCompanion.exe v$Version ($($Csc.FullName))"
& $Csc.FullName /nologo /optimize+ /target:winexe /platform:x64 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:$Output $Sources
if ($LASTEXITCODE -ne 0) {
    throw "ビルドに失敗しました (exit=$LASTEXITCODE)"
}

$SizeKb = [Math]::Round((Get-Item $Output).Length / 1KB, 1)
Write-Host "完了: $Output (${SizeKb} KB)"

# 無コンソール起動ヘルパー (AC8WsoLauncher.dll) をビルド
# MSVC (cl.exe + rc.exe) で標準 CRT 静的リンク (/MT)・スタック保護 (/GS)・CFG (/guard:cf)・VERSIONINFO 付き DLL を生成
$LauncherSrc = Join-Path $ProjectRoot "native\AC8WsoLauncher.c"
$LauncherRc = Join-Path $BinDir "AC8WsoLauncher.rc"
$LauncherRes = Join-Path $BinDir "AC8WsoLauncher.res"
$LauncherObj = Join-Path $BinDir "AC8WsoLauncher.obj"
$LauncherDll = Join-Path $BinDir "AC8WsoLauncher.dll"
$LauncherLib = Join-Path $BinDir "AC8WsoLauncher.lib"
$LauncherExp = Join-Path $BinDir "AC8WsoLauncher.exp"
$LauncherCmd = Join-Path $BinDir "_build_launcher.cmd"

$RcContent = @"
#include <winres.h>

VS_VERSION_INFO VERSIONINFO
 FILEVERSION $Version4Comma
 PRODUCTVERSION $Version4Comma
 FILEFLAGSMASK 0x3fL
 FILEFLAGS 0x0L
 FILEOS 0x40004L
 FILETYPE 0x2L
 FILESUBTYPE 0x0L
BEGIN
    BLOCK "StringFileInfo"
    BEGIN
        BLOCK "040904b0"
        BEGIN
            VALUE "CompanyName", "AC8 WSO Mod (Unofficial Fan-Made)"
            VALUE "FileDescription", "Launcher helper for ACE COMBAT 8 WSO Companion"
            VALUE "FileVersion", "$Version4"
            VALUE "InternalName", "AC8WsoLauncher"
            VALUE "LegalCopyright", "Unofficial fan-made mod"
            VALUE "OriginalFilename", "AC8WsoLauncher.dll"
            VALUE "ProductName", "ACE COMBAT 8 WSO Companion"
            VALUE "ProductVersion", "$Version"
        END
    END
    BLOCK "VarFileInfo"
    BEGIN
        VALUE "Translation", 0x0409, 1200
    END
END
"@

$VcVars64 = Get-ChildItem "C:\Program Files*\Microsoft Visual Studio" -Filter "vcvars64.bat" -Recurse -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending |
    Select-Object -First 1 |
    Select-Object -ExpandProperty FullName

if ($VcVars64) {
    Write-Host "ビルド中: AC8WsoLauncher.dll (MSVC / $VcVars64)"
    try {
        Set-Content -Path $LauncherRc -Value $RcContent -Encoding ASCII
        $CmdContent = @"
@echo off
call "$VcVars64" >nul
if errorlevel 1 exit /b %errorlevel%
rc.exe /nologo /fo "$LauncherRes" "$LauncherRc"
if errorlevel 1 exit /b %errorlevel%
cl.exe /nologo /O2 /W4 /MT /GS /guard:cf /LD /utf-8 "$LauncherSrc" "$LauncherRes" /Fo"$LauncherObj" /Fe"$LauncherDll" /link /MACHINE:X64 /DYNAMICBASE /NXCOMPAT /GUARD:CF /MANIFEST:NO kernel32.lib
exit /b %errorlevel%
"@
        Set-Content -Path $LauncherCmd -Value $CmdContent -Encoding ASCII
        & cmd.exe /c $LauncherCmd
        if ($LASTEXITCODE -ne 0) {
            throw "AC8WsoLauncher.dll のビルドに失敗しました (exit=$LASTEXITCODE)"
        }
    } finally {
        # 不要な中間生成物・インポートライブラリを掃除
        Remove-Item -Path $LauncherCmd, $LauncherRc, $LauncherRes, $LauncherObj, $LauncherLib, $LauncherExp -Force -ErrorAction SilentlyContinue
    }
    $DllSizeKb = [Math]::Round((Get-Item $LauncherDll).Length / 1KB, 1)
    Write-Host "完了: $LauncherDll (${DllSizeKb} KB)"
} elseif (Test-Path $LauncherDll) {
    Write-Warning "MSVC (vcvars64.bat) が見つからないため既存の AC8WsoLauncher.dll を再利用します。"
} else {
    throw "AC8WsoLauncher.dll をビルドするための MSVC (vcvars64.bat) が見つかりませんでした。"
}
