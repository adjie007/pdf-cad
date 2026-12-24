# Build satu file exe dengan compiler C# bawaan Windows, tanpa SDK atau paket unduhan.
param(
    [string]$Version = "0.0.0",
    [string]$Repository = "",
    [string]$OutDir = (Join-Path $PSScriptRoot "dist")
)
$ErrorActionPreference = "Stop"

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versi harus berbentuk X.Y.Z, bukan '$Version'." }
if ($Repository -and $Repository -notmatch '^[\w.-]+/[\w.-]+$') { throw "Repositori harus berbentuk pemilik/nama." }

$framework = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$metadata = Join-Path $env:WINDIR "System32\WinMetadata"
New-Item -ItemType Directory -Force $OutDir | Out-Null

$info = Join-Path $OutDir "BuildInfo.cs"
@"
[assembly: System.Reflection.AssemblyVersion("$Version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$Version.0")]
[assembly: System.Reflection.AssemblyTitle("Pdf CAD")]
namespace PdfCad { internal static class BuildInfo { public const string Repository = "$Repository"; } }
"@ | Set-Content -Path $info -Encoding utf8

$references = @(
    "System.dll", "System.Core.dll", "System.Drawing.dll", "System.Windows.Forms.dll", "System.Web.Extensions.dll", "System.IO.Compression.dll", "System.IO.Compression.FileSystem.dll",
    "System.Runtime.dll", "System.Runtime.WindowsRuntime.dll", "System.Runtime.InteropServices.WindowsRuntime.dll"
) | ForEach-Object { "/reference:$(Join-Path $framework $_)" }
$references += "Windows.Data", "Windows.Foundation", "Windows.Storage" |
    ForEach-Object { "/reference:$(Join-Path $metadata "$_.winmd")" }

$exe = Join-Path $OutDir "PdfCAD.exe"
$sources = @(Get-ChildItem (Join-Path $PSScriptRoot "src\*.cs") | ForEach-Object FullName) + $info
& (Join-Path $framework "csc.exe") /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ /utf8output `
    "/win32manifest:$(Join-Path $PSScriptRoot 'src\app.manifest')" `
    "/win32icon:$(Join-Path $PSScriptRoot 'assets\logo.ico')" `
    "/resource:$(Join-Path $PSScriptRoot 'assets\splash.png'),splash.png" "/out:$exe" @references @sources
if ($LASTEXITCODE -ne 0) { throw "Build gagal." }
Remove-Item $info

$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
Set-Content -Path "$exe.sha256" -Value "$hash  PdfCAD.exe" -Encoding ascii
Write-Host "Selesai: $exe ($((Get-Item $exe).Length) byte)"
