param([switch]$Test, [switch]$Package, [switch]$Preview, [switch]$Stage, [switch]$Installer)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $csc = Join-Path $framework 'csc.exe'
    New-Item -ItemType Directory -Path build -Force | Out-Null
    & $csc /nologo /optimize+ /out:build\IconBuilder.exe /r:System.Drawing.dll tools\Icon.cs
    if ($LASTEXITCODE) { throw 'Icon build failed' }
    & .\build\IconBuilder.exe build\FloatDesk.ico
    if ($LASTEXITCODE) { throw 'Icon creation failed' }
    $flags = @('/nologo','/optimize+','/codepage:65001','/platform:anycpu',
        '/win32manifest:src\app.manifest','/win32icon:build\FloatDesk.ico',
        '/resource:src\Panel.xaml,Panel.xaml','/resource:src\Settings.xaml,Settings.xaml',
        '/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
        '/r:System.Xaml.dll','/r:System.Runtime.Serialization.dll',"/r:$framework\WPF\WindowsBase.dll",
        "/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\PresentationFramework.dll")
    & $csc @flags /target:winexe /out:build\FloatDesk.exe src\*.cs
    if ($LASTEXITCODE) { throw 'FloatDesk build failed' }
    if ($Test -or $Preview) {
        & $csc @flags /target:exe /main:FloatDesk.Tests /out:build\Tests.exe src\*.cs tests\*.cs
        if ($LASTEXITCODE) { throw 'Test build failed' }
        if ($Preview) { & .\build\Tests.exe --preview } else { & .\build\Tests.exe }
        if ($LASTEXITCODE) { throw 'Tests failed' }
    }
    if (-not $Stage) { Copy-Item -LiteralPath build\FloatDesk.exe -Destination .\FloatDesk.exe -Force }
    $version = ([version](Get-Item build\FloatDesk.exe).VersionInfo.FileVersion).ToString(3)
    if ($Package) {
        Compress-Archive -LiteralPath build\FloatDesk.exe,.\README.md -DestinationPath ".\FloatDesk-$version-portable.zip" -Force
    }
    if ($Installer) {
        $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
        if (-not $iscc) {
            $iscc = @("$env:LOCALAPPDATA\Programs", $env:ProgramFiles, ${env:ProgramFiles(x86)}) |
                Where-Object { $_ } | ForEach-Object { Join-Path $_ 'Inno Setup 7\ISCC.exe' } |
                Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        }
        if (-not $iscc) { throw 'Install Inno Setup 7 or add ISCC.exe to PATH to build the installer.' }
        & $iscc --quiet "--define=AppVersion=$version" installer\FloatDesk.iss
        if ($LASTEXITCODE) { throw 'Installer build failed' }
    }
    Write-Host "FloatDesk $version ready."
} finally {
    Pop-Location
}
