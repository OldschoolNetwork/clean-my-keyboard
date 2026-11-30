$ErrorActionPreference = 'Stop'
$compiler = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
}
$output = Join-Path $PSScriptRoot 'publish'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$arguments = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warn:4', '/warnaserror+',
    '/codepage:65001', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    ('/out:' + (Join-Path $output 'CleanMyKeyboard.exe')),
    ('/win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest')),
    ('/win32icon:' + (Join-Path $PSScriptRoot 'CleanMyKeyboard.ico')),
    (Join-Path $PSScriptRoot 'Program.cs'),
    (Join-Path $PSScriptRoot 'CleanSession.cs')
)
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "Compiler exit code $LASTEXITCODE" }
Get-Item -LiteralPath (Join-Path $output 'CleanMyKeyboard.exe')
