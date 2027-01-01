#Requires -Version 5.1
<#
.SYNOPSIS
  生成综合扫描样图 all_scan_cases.dwg，并用 AutoCAD 2024 accoreconsole 跑完全部扫描断言。

.DESCRIPTION
  兼容 Windows PowerShell 5.1。请在已安装 AutoCAD 2015~2024 x64 的电脑上，于仓库根目录执行：
    powershell -ExecutionPolicy Bypass -File .\scripts\run-frame-scan-all-cases.ps1

  可选参数：
    -AccoreConsole  指定 accoreconsole.exe 路径
    -OutputDir      指定 DWG / 日志输出目录
    -SkipBuild      跳过编译，直接使用已有 DLL
#>
param(
    [string]$AccoreConsole = "",
    [string]$OutputDir = "",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

function Find-AccoreConsole {
    param([string]$Hint)
    if ($Hint -and (Test-Path -LiteralPath $Hint)) {
        return (Resolve-Path -LiteralPath $Hint).Path
    }

    $candidates = @(
        "${env:ProgramFiles}\Autodesk\AutoCAD 2024\accoreconsole.exe",
        "${env:ProgramFiles}\Autodesk\AutoCAD 2023\accoreconsole.exe",
        "${env:ProgramFiles}\Autodesk\AutoCAD 2022\accoreconsole.exe",
        "${env:ProgramFiles}\Autodesk\AutoCAD 2021\accoreconsole.exe",
        "${env:ProgramFiles}\Autodesk\AutoCAD 2020\accoreconsole.exe"
    )
    foreach ($path in $candidates) {
        if (Test-Path -LiteralPath $path) {
            return $path
        }
    }

    $found = Get-ChildItem -Path "${env:ProgramFiles}\Autodesk" -Filter "accoreconsole.exe" -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($found) {
        return $found.FullName
    }

    throw "未找到 accoreconsole.exe。请安装 AutoCAD 2024，或用 -AccoreConsole 指定路径。"
}

function Find-AcadTemplate {
    $roots = @(
        "${env:ProgramFiles}\Autodesk\AutoCAD 2024\UserDataCache",
        "${env:LOCALAPPDATA}\Autodesk"
    )
    foreach ($root in $roots) {
        if (-not (Test-Path -LiteralPath $root)) {
            continue
        }
        $dwt = Get-ChildItem -Path $root -Filter "acad.dwt" -Recurse -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($dwt) {
            return $dwt.FullName
        }
    }
    return $null
}

if (-not $SkipBuild) {
    Write-Host "正在编译 AutoCAD 插件与综合扫描自检..."
    dotnet build (Join-Path $repoRoot "src\AcadBatchPlot\AcadBatchPlot.csproj") -c Release
    if ($LASTEXITCODE -ne 0) { throw "AcadBatchPlot 编译失败。" }
    dotnet build (Join-Path $repoRoot "tests\FrameScanAllCasesSelfCheck\FrameScanAllCasesSelfCheck.csproj") -c Release
    if ($LASTEXITCODE -ne 0) { throw "FrameScanAllCasesSelfCheck 编译失败。" }
}

$pluginDll = Join-Path $repoRoot "bin-acad\AcadBatchPlot.dll"
$testDll = Join-Path $repoRoot "bin-test-acad\FrameScanAllCasesSelfCheck.dll"
if (-not (Test-Path -LiteralPath $pluginDll)) { throw "找不到 $pluginDll" }
if (-not (Test-Path -LiteralPath $testDll)) { throw "找不到 $testDll" }

if (-not $OutputDir) {
    $OutputDir = Join-Path $repoRoot "tests\FrameScanAllCasesSelfCheck\out"
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$env:FRAME_SCAN_OUT = (Resolve-Path -LiteralPath $OutputDir).Path

$console = Find-AccoreConsole -Hint $AccoreConsole
$template = Find-AcadTemplate
$workDir = Join-Path $env:TEMP ("FrameScanAllCases_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $workDir | Out-Null
$seedDwg = Join-Path $workDir "seed.dwg"
if ($template) {
    Copy-Item -LiteralPath $template -Destination $seedDwg -Force
}

$scrPath = Join-Path $workDir "run.scr"
$pluginScr = $pluginDll.Replace("\", "/")
$testScr = $testDll.Replace("\", "/")
@(
    "FILEDIA 0"
    "CMDDIA 0"
    "SECURELOAD 0"
    "NETLOAD"
    $pluginScr
    "NETLOAD"
    $testScr
    "LA_TEST_FRAME_SCAN_ALL"
    "_.QUIT"
    "_Y"
) | Set-Content -LiteralPath $scrPath -Encoding ASCII

Write-Host "accoreconsole: $console"
Write-Host "输出目录: $($env:FRAME_SCAN_OUT)"
Write-Host "综合 DWG 将写到: $(Join-Path $env:FRAME_SCAN_OUT 'all_scan_cases.dwg')"

$consoleArgs = @("/s", $scrPath)
if (Test-Path -LiteralPath $seedDwg) {
    $consoleArgs = @("/i", $seedDwg, "/s", $scrPath)
}

& $console @consoleArgs
$consoleExit = $LASTEXITCODE

$logPath = Join-Path $env:FRAME_SCAN_OUT "frame_scan_all_cases.log"
if (-not (Test-Path -LiteralPath $logPath)) {
    throw "未生成日志 $logPath 。accoreconsole 退出码 $consoleExit"
}

Write-Host ""
Write-Host "======== 扫描自检日志 ========"
Get-Content -LiteralPath $logPath -Encoding UTF8 | ForEach-Object { Write-Host $_ }

$failLine = Select-String -LiteralPath $logPath -Pattern "FRAME_SCAN_FAILURES=(\d+)" | Select-Object -Last 1
$failCount = 999
if ($failLine) {
    $failCount = [int]$failLine.Matches[0].Groups[1].Value
}

$dwgPath = Join-Path $env:FRAME_SCAN_OUT "all_scan_cases.dwg"
if (Test-Path -LiteralPath $dwgPath) {
    Write-Host ""
    Write-Host "可在 AutoCAD 中打开核对: $dwgPath"
}

if ($failCount -ne 0) {
    throw "综合扫描自检失败，失败条数 $failCount"
}

Write-Host "综合扫描自检全部通过。"
exit 0
