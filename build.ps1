$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $sources=(Get-ChildItem -File *.cs).FullName
    & $compiler /nologo /target:winexe /win32icon:icons\app\AriaDock.ico /win32manifest:DownloadManager.manifest /resource:icons\buttons.resources,buttons.resources /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /out:DownloadManager.exe $sources
    if($LASTEXITCODE){throw 'Application build failed. Close running copies before rebuilding.'}
    python installer\build.py
    if($LASTEXITCODE){throw 'Installer build failed.'}
} finally { Pop-Location }
