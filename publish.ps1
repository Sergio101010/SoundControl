# Genera dist\SoundControl.exe: un solo archivo que funciona sin instalar .NET.
# Uso:  .\publish.ps1            (versión del proyecto)
#       .\publish.ps1 -Version 1.1.0
param([string]$Version)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet test SoundControl.slnx --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Las pruebas fallaron: no se publica.' }

$arguments = @(
    'publish', 'src/SoundControl.App/SoundControl.App.csproj',
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    # Sin compresión: el archivo pesa el doble, pero comprimido gasta ~60 MB más de RAM mientras está en la bandeja.
    '-p:DebugType=none',
    '-o', 'dist', '--nologo'
)
if ($Version) { $arguments += "-p:Version=$Version" }

$running = Get-Process SoundControl -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$PSScriptRoot\dist\*" }
if ($running) { throw 'SoundControl está abierto desde dist. Ciérralo (icono de la bandeja > Salir) y vuelve a publicar.' }
if (Test-Path dist) { Remove-Item dist -Recurse -Force }
dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw 'La publicación falló.' }

$exe = Get-Item dist\SoundControl.exe
'{0}  {1:N1} MB  versión {2}' -f $exe.FullName, ($exe.Length / 1MB), $exe.VersionInfo.ProductVersion
