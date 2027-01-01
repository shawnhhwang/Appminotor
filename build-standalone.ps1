<#
.SYNOPSIS
    建置不需安裝 .NET 8 Runtime 的獨立單檔執行檔（Self-Contained Single-File）。

.PARAMETER Runtime
    目標平台 RID，預設為 win-x64（可選 win-x86、win-arm64）。

.PARAMETER Configuration
    建置組態，預設為 Release。

.PARAMETER OutputDir
    輸出資料夾路徑，預設為 publish\<Runtime>-standalone。

.PARAMETER SkipTests
    加上此參數可略過單元測試直接發佈。

.EXAMPLE
    .\build-standalone.ps1
    .\build-standalone.ps1 -Runtime win-x86 -SkipTests
    .\build-standalone.ps1 -OutputDir D:\Deploy\AppMonitor
#>
param(
    [ValidateSet("win-x64", "win-x86", "win-arm64")]
    [string]$Runtime = "win-x64",

    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",

    [string]$OutputDir = "",

    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

$RepoRoot = $PSScriptRoot
$ProjectPath = Join-Path $RepoRoot "src\AppMonitor.UI\AppMonitor.UI.csproj"
$SolutionPath = Join-Path $RepoRoot "AppMonitor.sln"

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot "publish\$Runtime-standalone"
} elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot $OutputDir
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error "找不到 dotnet SDK，請先安裝 .NET 8.0 SDK。"
    exit 1
}

Write-Host "=== AppMonitor 獨立執行檔建置 ===" -ForegroundColor Cyan
Write-Host "Runtime       : $Runtime"
Write-Host "Configuration : $Configuration"
Write-Host "OutputDir     : $OutputDir"
Write-Host ""

if (-not $SkipTests) {
    Write-Host "[1/3] 執行單元測試..." -ForegroundColor Yellow
    dotnet test $SolutionPath -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        Write-Error "單元測試失敗，中止發佈。"
        exit $LASTEXITCODE
    }
} else {
    Write-Host "[1/3] 已略過單元測試。" -ForegroundColor DarkGray
}

Write-Host "[2/3] 清理輸出目錄..." -ForegroundColor Yellow
if (Test-Path $OutputDir) {
    Remove-Item -Path $OutputDir -Recurse -Force
}

Write-Host "[3/3] 發佈單檔獨立執行檔（免安裝 .NET Runtime）..." -ForegroundColor Yellow
dotnet publish $ProjectPath `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    Write-Error "發佈失敗（ExitCode: $LASTEXITCODE）。"
    exit $LASTEXITCODE
}

$ExePath = Join-Path $OutputDir "AppMonitor.exe"
$ConfigPath = Join-Path $OutputDir "appsettings.json"

if (-not (Test-Path $ExePath)) {
    Write-Error "發佈完成但找不到執行檔：$ExePath"
    exit 1
}
if (-not (Test-Path $ConfigPath)) {
    Write-Error "發佈完成但找不到設定檔：$ConfigPath"
    exit 1
}

$SizeMB = [math]::Round((Get-Item $ExePath).Length / 1MB, 2)
Write-Host ""
Write-Host "=== 建置成功 ===" -ForegroundColor Green
Write-Host "執行檔：$ExePath ($SizeMB MB)"
Write-Host "設定檔：$ConfigPath"
Write-Host "直接將整個資料夾複製到目標 Windows 主機即可執行，無需安裝 .NET Runtime。"
