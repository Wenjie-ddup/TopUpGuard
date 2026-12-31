param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

try {
    $root = Split-Path $PSScriptRoot -Parent
    $exeDir = Join-Path $root "src\TopUpGuard\bin\$Configuration\net48"
    $exe = Join-Path $exeDir "TopUpGuard.exe"

    if (-not (Test-Path -LiteralPath $exe)) {
        $sln = Join-Path $root "TopUpGuard.sln"
        & dotnet build $sln -c $Configuration
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed with exit code $LASTEXITCODE"
        }
    }

    if (-not (Test-Path -LiteralPath $exe)) {
        throw "TopUpGuard.exe not found after build: $exe"
    }

    $configFile = Join-Path $exeDir "TopUpGuard.exe.config"
    if (-not (Test-Path -LiteralPath $configFile)) {
        throw "TopUpGuard.exe.config not found: $configFile"
    }

    $distDir = Join-Path $root "dist-release"
    $stageDir = Join-Path $distDir "TopUpGuard-win-x64"
    if (Test-Path -LiteralPath $stageDir) {
        Remove-Item -LiteralPath $stageDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    Copy-Item -LiteralPath $exe -Destination (Join-Path $stageDir "TopUpGuard.exe") -Force
    Copy-Item -LiteralPath $configFile -Destination (Join-Path $stageDir "TopUpGuard.exe.config") -Force

    $readmeZhSrc = Join-Path $root "README.zh-CN.md"
    if (Test-Path -LiteralPath $readmeZhSrc) {
        Copy-Item -LiteralPath $readmeZhSrc -Destination (Join-Path $stageDir "README.zh-CN.md") -Force
    }
    $licenseSrc = Join-Path $root "LICENSE"
    if (Test-Path -LiteralPath $licenseSrc) {
        Copy-Item -LiteralPath $licenseSrc -Destination (Join-Path $stageDir "LICENSE") -Force
    }

    $readmeLines = @(
        "TopUpGuard - Portable Battery Charge Protection (Windows x64)",
        "===========================================================",
        "",
        "System requirements:",
        "- Windows 10 or Windows 11 (64-bit / x64).",
        "- .NET Framework 4.8 or later (preinstalled on Windows 10 1903+ and Windows 11).",
        "- Lenovo Idea / ThinkBook models: Lenovo Vantage with the IdeaNotebookAddin component installed.",
        "- Dell, HP, and ASUS support is Experimental and interface-dependent. Verify charge behavior on your machine.",
        "",
        "Quick start:",
        "1. Extract this zip to a fixed local folder, for example D:\Tools\TopUpGuard\. Do not run from inside the zip.",
        "2. Run TopUpGuard.exe. It sits in the notification area (system tray); click the tray icon to open the panel.",
        "3. Right-click the tray icon for protection targets, temporary top-up, Language (Auto / Simplified Chinese / English),",
        "   Start with Windows, Export Diagnostics (JSON), and Restart as administrator.",
        "4. If startup optimization software blocks auto-start, allow TopUpGuard there or create a Task Scheduler logon task",
        "   with ExecutionTimeLimit = PT0S. See README.zh-CN.md for the exact command and explanation.",
        "",
        "Windows SmartScreen note:",
        "TopUpGuard is not code-signed. SmartScreen may display 'Windows protected your PC' on first launch.",
        "Verify the zip SHA256 hash against SHA256SUMS.txt from the GitHub Release before choosing More info -> Run anyway.",
        "Official release zips are produced by GitHub Actions from tagged commits (see .github/workflows/ci.yml).",
        "",
        "Documentation:",
        "- README.zh-CN.md (full Chinese guide included in this package)",
        "- https://github.com/Wenjie-ddup/TopUpGuard (README.md in English and README.zh-CN.md in Chinese)",
        "",
        "License: MIT (see LICENSE). Unofficial community tool; not affiliated with or endorsed by Lenovo, Dell, HP, or ASUS."
    )
    Set-Content -Path (Join-Path $stageDir "README.txt") -Value $readmeLines -Encoding Ascii

    $zipName = "TopUpGuard-$Version-win-x64.zip"
    $zipPath = Join-Path $distDir $zipName
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stageDir,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $zipStream = [System.IO.File]::OpenRead($zipPath)
        try { $hashBytes = $sha.ComputeHash($zipStream) } finally { $zipStream.Dispose() }
    } finally {
        $sha.Dispose()
    }
    $hash = ([System.BitConverter]::ToString($hashBytes)).Replace("-", "").ToLowerInvariant()
    $sumsPath = Join-Path $distDir "SHA256SUMS.txt"
    Set-Content -Path $sumsPath -Value "$hash  $zipName" -Encoding Ascii

    Write-Output ("BUILD_ZIP_PATH=" + $zipPath)
    Write-Output ("BUILD_SHA256=" + $hash)
    Write-Output "BUILD_PACKAGE_SUCCESS=True"
    exit 0
}
catch {
    Write-Error ($_ | Out-String)
    exit 1
}
