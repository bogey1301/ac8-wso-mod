# Windows 標準 csc.exe で単一バイナリ版 WSO コンパニオンアプリ (AC8WsoCompanion.exe) と
# 無コンソール起動ヘルパー (AC8WsoLauncher.dll) をビルドします。
# 外部依存・Node.js 不要（Nexus Mods 配布用）。
$ErrorActionPreference = "Stop"

$ProjectRoot = Split-Path -Parent $PSScriptRoot
$VersionFile = Join-Path $ProjectRoot "VERSION"
if (-not (Test-Path $VersionFile)) {
    throw "VERSION ファイルが見つかりません: $VersionFile"
}
$Version = (Get-Content -Path $VersionFile -Raw -Encoding UTF8).Trim()
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "VERSION ファイルが空です: $VersionFile"
}

$SourceDir = Join-Path $ProjectRoot "native\Companion"
$BuildInfoPath = Join-Path $SourceDir "BuildInfo.cs"
$BuildInfoContent = @"
// このファイルは scripts/build-companion.ps1 がルート VERSION から自動生成します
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
# clang / lld-link と Windows SDK が存在する環境でネイティブ DLL（kernel32.dll のみ依存）を生成する
$LauncherSrc = Join-Path $ProjectRoot "native\AC8WsoLauncher.c"
$LauncherObj = Join-Path $BinDir "AC8WsoLauncher.obj"
$LauncherDll = Join-Path $BinDir "AC8WsoLauncher.dll"
$LauncherLib = Join-Path $BinDir "AC8WsoLauncher.lib"
$LauncherExp = Join-Path $BinDir "AC8WsoLauncher.exp"

$ClangExe = Get-Command "clang.exe" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $ClangExe) {
    $DefaultClang = "C:\Program Files\clang+llvm-22.1.0-x86_64-pc-windows-msvc\bin\clang.exe"
    if (Test-Path $DefaultClang) { $ClangExe = $DefaultClang }
}
$LldLinkExe = if ($ClangExe) { Join-Path (Split-Path -Parent $ClangExe) "lld-link.exe" } else { $null }
$SdkKernel32 = $null
if (Test-Path "C:\Program Files (x86)\Windows Kits\10\Lib") {
    $SdkKernel32 = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\Lib" -Directory |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName "um\x64\kernel32.lib" } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1
}

if ($ClangExe -and $LldLinkExe -and (Test-Path $LldLinkExe) -and $SdkKernel32) {
    Write-Host "ビルド中: AC8WsoLauncher.dll ($ClangExe)"
    & $ClangExe -target x86_64-pc-windows-msvc -c -O2 -Wall -Wextra -ffreestanding -fno-builtin -fno-stack-protector -mno-stack-arg-probe $LauncherSrc -o $LauncherObj
    if ($LASTEXITCODE -ne 0) {
        throw "AC8WsoLauncher.dll のコンパイルに失敗しました (exit=$LASTEXITCODE)"
    }
    & $LldLinkExe /DLL /MACHINE:X64 /SUBSYSTEM:WINDOWS /NODEFAULTLIB /ENTRY:_DllMainCRTStartup "/OUT:$LauncherDll" $LauncherObj $SdkKernel32
    if ($LASTEXITCODE -ne 0) {
        throw "AC8WsoLauncher.dll のリンクに失敗しました (exit=$LASTEXITCODE)"
    }
    # 不要な中間生成物・インポートライブラリを掃除
    Remove-Item -Path $LauncherObj, $LauncherLib, $LauncherExp -Force -ErrorAction SilentlyContinue
    $DllSizeKb = [Math]::Round((Get-Item $LauncherDll).Length / 1KB, 1)
    Write-Host "完了: $LauncherDll (${DllSizeKb} KB)"
} elseif (Test-Path $LauncherDll) {
    Write-Warning "clang / Windows SDK が見つからないため既存の AC8WsoLauncher.dll を再利用します。"
} else {
    throw "AC8WsoLauncher.dll をビルドするための clang / lld-link / Windows SDK が見つかりませんでした。"
}
