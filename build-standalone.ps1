<#
.SYNOPSIS
    建置不需安裝 .NET 8 Runtime 的獨立單檔執行檔（Self-Contained Single-File）。

.PARAMETER Runtime
    目標平台 RID，預設為 win-x64（可選 win-x64、win-x86、win-arm64 或 all）。

.PARAMETER Configuration
    建置組態，預設為 Release。

.PARAMETER OutputDir
    輸出資料夾路徑。單一平台預設為 publish\<Runtime>-standalone；
    all 模式下預設為 publish\，並於其下建立 <rid>-standalone 子資料夾。

.PARAMETER SkipTests
    加上此參數可略過單元測試直接發佈。

.EXAMPLE
    .\build-standalone.ps1
    .\build-standalone.ps1 -Runtime all
    .\build-standalone.ps1 -Runtime win-x86 -SkipTests
    .\build-standalone.ps1 -OutputDir D:\Deploy\AppMonitor
#>
param(
    [ValidateSet("win-x64", "win-x86", "win-arm64", "all")]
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

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error "找不到 dotnet SDK，請先安裝 .NET 8.0 SDK。"
    exit 1
}

$Rids = if ($Runtime -eq "all") { @("win-x64", "win-x86", "win-arm64") } else { @($Runtime) }

$BaseOutputDir = ""
if (-not [string]::IsNullOrWhiteSpace($OutputDir)) {
    $BaseOutputDir = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $RepoRoot $OutputDir }
} else {
    $BaseOutputDir = Join-Path $RepoRoot "publish"
}

Write-Host "=== AppMonitor 獨立執行檔建置 ===" -ForegroundColor Cyan
Write-Host "Runtime       : $($Rids -join ', ')"
Write-Host "Configuration : $Configuration"
Write-Host "BaseOutputDir : $BaseOutputDir"
Write-Host ""

if (-not $SkipTests) {
    Write-Host "[1/2] 執行單元測試..." -ForegroundColor Yellow
    dotnet test $SolutionPath -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        Write-Error "單元測試失敗，中止發佈。"
        exit $LASTEXITCODE
    }
} else {
    Write-Host "[1/2] 已略過單元測試。" -ForegroundColor DarkGray
}

$Summary = @()

Write-Host "[2/2] 開始發佈單檔獨立執行檔（免安裝 .NET Runtime）..." -ForegroundColor Yellow
foreach ($Rid in $Rids) {
    $TargetDir = if ($Runtime -eq "all" -or [string]::IsNullOrWhiteSpace($OutputDir)) {
        Join-Path $BaseOutputDir "$Rid-standalone"
    } else {
        $BaseOutputDir
    }

    Write-Host ""
    Write-Host "--- 發佈 $Rid -> $TargetDir ---" -ForegroundColor Cyan

    if (Test-Path $TargetDir) {
        Remove-Item -Path $TargetDir -Recurse -Force
    }

    dotnet publish $ProjectPath `
        -c $Configuration `
        -r $Rid `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $TargetDir

    if ($LASTEXITCODE -ne 0) {
        Write-Error "發佈 $Rid 失敗（ExitCode: $LASTEXITCODE）。"
        exit $LASTEXITCODE
    }

    $ExePath = Join-Path $TargetDir "AppMonitor.exe"
    $ConfigPath = Join-Path $TargetDir "appsettings.json"

    if (-not (Test-Path $ExePath)) {
        Write-Error "發佈 $Rid 完成但找不到執行檔：$ExePath"
        exit 1
    }
    if (-not (Test-Path $ConfigPath)) {
        Write-Error "發佈 $Rid 完成但找不到設定檔：$ConfigPath"
        exit 1
    }

    $SizeMB = [math]::Round((Get-Item $ExePath).Length / 1MB, 2)
    $Summary += [PSCustomObject]@{
        Runtime = $Rid
        SizeMB  = "$SizeMB MB"
        ExePath = $ExePath
    }
}

Write-Host ""
Write-Host "=== 建置成功 ===" -ForegroundColor Green
$Summary | Format-Table -AutoSize
Write-Host "直接將對應平台的資料夾複製到目標 Windows 主機即可執行，無需安裝 .NET Runtime。"
