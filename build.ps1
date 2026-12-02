<#
.SYNOPSIS
Builds AriaDock: the WinForms executable, the unit tests, and the offline MSI.

.DESCRIPTION
The app targets .NET Framework 4.8 and is compiled with the in-box C# 5 compiler,
so no SDK, NuGet restore, or Visual Studio installation is required.

.PARAMETER SkipTests
Build the executable without running the C# and JavaScript test suites.

.PARAMETER SkipInstaller
Build the executable and tests without producing the MSI (msilib is required).

.PARAMETER Clean
Remove previous build output before building.

.PARAMETER Python
Python 3.11/3.12 interpreter used for the installer. Defaults to "python".

.PARAMETER Node
Node.js interpreter used for the extension tests. Defaults to "node" when available.
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$SkipInstaller,
    [switch]$Clean,
    [string]$Python = 'python',
    [string]$Node = 'node'
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $artifactRoot = Join-Path $PSScriptRoot 'artifacts'
    $testOutput = Join-Path $artifactRoot 'tests'
    $appExe = Join-Path $PSScriptRoot 'DownloadManager.exe'
    $msiPath = Join-Path $PSScriptRoot 'AriaDock-Setup-x64.msi'

    function Write-Step([string]$message) {
        Write-Host ''
        Write-Host "==> $message" -ForegroundColor Cyan
    }

    function Resolve-Version {
        $assembly = Get-Content (Join-Path $PSScriptRoot 'src\AriaDock\AssemblyInfo.cs') -Raw
        $match = [regex]::Match($assembly, 'AssemblyInformationalVersion\("(?<version>[^"]+)"\)')
        if (-not $match.Success) { throw 'AssemblyInfo.cs does not declare AssemblyInformationalVersion.' }
        $version = $match.Groups['version'].Value
        if ($version -notmatch '^\d+\.\d+\.\d+$') {
            throw "Version '$version' must use major.minor.patch so the MSI accepts it."
        }
        $core = Get-Content (Join-Path $PSScriptRoot 'src\AriaDock.Core\AppPaths.cs') -Raw
        if ($core -notmatch ('Version\s*=\s*"' + [regex]::Escape($version) + '"')) {
            throw "AppInfo.Version in AppPaths.cs must match AssemblyInfo.cs ($version)."
        }
        return $version
    }

    function Resolve-Compiler {
        $candidates = @(
            (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
            (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
        )
        foreach ($candidate in $candidates) {
            if (Test-Path $candidate) { return $candidate }
        }
        throw '.NET Framework 4.8 (csc.exe) was not found. Install the .NET Framework 4.8 developer pack.'
    }

    function Invoke-NodeTests {
        if ($SkipTests) { return }
        $nodeCommand = Get-Command $Node -ErrorAction SilentlyContinue
        if (-not $nodeCommand) {
            Write-Warning "Node.js ('$Node') was not found; skipping the browser extension tests."
            return
        }
        $nodePath = if ($nodeCommand.Source) { $nodeCommand.Source } else { $nodeCommand.Path }
        $testFiles = @(Get-ChildItem (Join-Path $PSScriptRoot 'tests\js') -Filter '*.test.mjs' -Recurse |
            ForEach-Object { $_.FullName })
        if ($testFiles.Count -eq 0) { throw 'No JavaScript tests were found under tests\js.' }
        Write-Step 'Running browser extension tests'
        & $nodePath --test @testFiles
        if ($LASTEXITCODE -ne 0) { throw 'Browser extension tests failed.' }
    }

    if ($Clean) {
        Write-Step 'Cleaning previous output'
        foreach ($path in @($artifactRoot, $appExe, $msiPath)) {
            if (Test-Path $path) { Remove-Item $path -Recurse -Force }
        }
    }

    $version = Resolve-Version
    $compiler = Resolve-Compiler
    New-Item -ItemType Directory -Force -Path $testOutput | Out-Null

    $appSources = @(Get-ChildItem (Join-Path $PSScriptRoot 'src\AriaDock') -Filter '*.cs' -Recurse |
        ForEach-Object { $_.FullName })
    $coreSources = @(Get-ChildItem (Join-Path $PSScriptRoot 'src\AriaDock.Core') -Filter '*.cs' -Recurse |
        ForEach-Object { $_.FullName })
    $testSources = @(Get-ChildItem (Join-Path $PSScriptRoot 'tests\AriaDock.Tests') -Filter '*.cs' -Recurse |
        ForEach-Object { $_.FullName })
    if ($appSources.Count -eq 0 -or $coreSources.Count -eq 0) { throw 'No C# sources were found under src\\.' }

    $references = @(
        '/r:System.Security.dll',
        '/r:System.Web.Extensions.dll',
        '/r:System.IO.Compression.dll',
        '/r:System.IO.Compression.FileSystem.dll'
    )

    Write-Step "Building AriaDock $version"
    & $compiler /nologo /target:winexe /optimize+ /warn:4 `
        '/win32icon:icons\app\AriaDock.ico' `
        '/win32manifest:DownloadManager.manifest' `
        '/resource:icons\buttons.resources,buttons.resources' `
        "/out:$appExe" @references @appSources @coreSources
    if ($LASTEXITCODE -ne 0) {
        throw 'Application build failed. Close any running copies of AriaDock and try again.'
    }

    Write-Step 'Building unit tests'
    $testReferences = @('/r:System.Security.dll', '/r:System.Web.Extensions.dll')
    $testExe = Join-Path $testOutput 'AriaDock.Tests.exe'
    & $compiler /nologo /target:exe /optimize+ /warn:4 "/out:$testExe" @testReferences @coreSources @testSources
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }

    if (-not $SkipTests) {
        Write-Step 'Running C# unit tests'
        & $testExe
        if ($LASTEXITCODE -ne 0) { throw 'Unit tests failed.' }
    }

    Invoke-NodeTests

    if (-not $SkipInstaller) {
        Write-Step 'Building offline MSI'
        $pythonCommand = Get-Command $Python -ErrorAction SilentlyContinue
        if (-not $pythonCommand) {
            throw "Python ('$Python') was not found. Install Python 3.11/3.12, pass -Python <path>, or use -SkipInstaller."
        }
        $pythonPath = if ($pythonCommand.Source) { $pythonCommand.Source } else { $pythonCommand.Path }
        $env:ARIADOCK_VERSION = $version
        try {
            & $pythonPath (Join-Path $PSScriptRoot 'installer\build.py')
            if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
        } finally {
            Remove-Item Env:\ARIADOCK_VERSION -ErrorAction SilentlyContinue
        }
        if (-not (Test-Path $msiPath)) { throw 'The installer build did not produce AriaDock-Setup-x64.msi.' }

        Write-Step 'Validating MSI tables'
        & $pythonPath (Join-Path $PSScriptRoot 'installer\verify.py')
        if ($LASTEXITCODE -ne 0) { throw 'Installer verification failed.' }
    }

    Write-Step 'Build complete'
    $exeInfo = Get-Item $appExe
    Write-Host ("  DownloadManager.exe  {0,10:N0} bytes  v{1}" -f $exeInfo.Length, $version)
    if (Test-Path $msiPath) {
        Write-Host ("  AriaDock-Setup-x64.msi  {0,8:N0} bytes" -f (Get-Item $msiPath).Length)
    }
    if (-not $SkipTests) { Write-Host '  C# and JavaScript tests passed' }
} finally {
    Pop-Location
}
