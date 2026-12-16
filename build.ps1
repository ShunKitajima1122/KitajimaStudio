$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw "The 64-bit .NET Framework C# compiler was not found at $compiler."
}

$sourceDirectory = Join-Path $PSScriptRoot 'src'
$sources = @(Get-ChildItem -LiteralPath $sourceDirectory -Filter '*.cs' -File | Sort-Object Name)
if ($sources.Count -eq 0) {
    throw "No C# source files were found in $sourceDirectory."
}

$buildDirectory = Join-Path $PSScriptRoot 'build'
$executable = Join-Path $buildDirectory 'KitajimaStudio.exe'
$icon = Join-Path $PSScriptRoot 'assets\KitajimaStudio.ico'
$compilerArguments = @(
    '/nologo'
    '/target:winexe'
    '/platform:x64'
    '/optimize+'
    '/reference:System.Windows.Forms.dll'
    '/reference:System.Drawing.dll'
    "/out:$executable"
)
if (Test-Path -LiteralPath $icon -PathType Leaf) {
    $compilerArguments += "/win32icon:$icon"
}
$compilerArguments += $sources.FullName

New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
& $compiler @compilerArguments
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (compiler exit code $LASTEXITCODE)."
}

Write-Output "Built $executable"
