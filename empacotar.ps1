# Gera app\ (uso neste PC) e, com -Zip, dist\Transcritor.zip (portatil, com modelos).
param([switch]$Zip)
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot; $app = "$raiz\app"
if (Get-Process Transcritor -ErrorAction SilentlyContinue) { throw 'Feche o Transcritor antes de empacotar.' }
# Usa o .NET instalado na pasta do usuario (sem administrador) ou, se nao houver, o do PATH.
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
if (Test-Path $dotnet) { $env:DOTNET_ROOT = Split-Path $dotnet } else { $dotnet = 'dotnet' }
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
& $dotnet publish "$raiz\src\Transcritor" -c Release -o $app -v q --nologo -p:SelfContained=true -p:DebugType=none -p:SatelliteResourceLanguages=pt-BR
if ($LASTEXITCODE) { throw 'Falha ao compilar.' }
Get-ChildItem "$app\runtimes" -Directory | Where-Object Name -ne 'win-x64' | Remove-Item -Recurse -Force
# O Whisper precisa do Visual C++; na pasta dele, dispensa a instalacao com administrador.
foreach ($d in 'msvcp140', 'vcruntime140', 'vcruntime140_1', 'vcomp140') { Copy-Item "$env:SystemRoot\System32\$d.dll" "$app\runtimes\win-x64" }
Copy-Item "$raiz\LEIA-ME.txt" $app
if (-not $Zip) { return }
New-Item -ItemType Directory -Force "$raiz\dist" | Out-Null
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$destino = "$raiz\dist\Transcritor.zip"; if (Test-Path $destino) { Remove-Item $destino -Force }
$z = [IO.Compression.ZipFile]::Open($destino, 'Create')
try {
    foreach ($f in Get-ChildItem $app -Recurse -File) {
        $n = 'Transcritor/' + $f.FullName.Substring($app.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f.FullName, $n, 'Fastest')
    }
    foreach ($m in 'ggml-small-q8_0.bin', 'ggml-large-v3-turbo-q5_0.bin', 'ggml-silero-v6.2.0.bin') {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, "$env:LOCALAPPDATA\Transcritor\models\$m", "Transcritor/models/$m", 'NoCompression')
    }
} finally { $z.Dispose() }
