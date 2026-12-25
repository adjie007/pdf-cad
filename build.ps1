# Build satu file exe dengan PyInstaller. Dipakai GitHub Actions; lokal opsional.
param(
    [string]$Version = "0.0.0",
    [string]$Repository = ""
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versi harus berbentuk X.Y.Z, bukan '$Version'." }
if ($Repository -and $Repository -notmatch '^[\w.-]+/[\w.-]+$') { throw "Repositori harus berbentuk pemilik/nama." }

Set-Content -Path "src\build_info.py" -Encoding ascii -Value "VERSION = `"$Version`"`nREPOSITORY = `"$Repository`""

python -m PyInstaller --noconfirm --clean --onefile --noconsole --name PdfCAD `
    --icon "$PSScriptRoot\assets\logo.ico" `
    --add-data "$PSScriptRoot\assets\logo.ico;assets" `
    --add-data "$PSScriptRoot\assets\logo.png;assets" `
    --add-data "$PSScriptRoot\assets\splash.png;assets" `
    --collect-all tkinterdnd2 --collect-all pypdfium2 --collect-all pypdfium2_raw `
    --paths src --workpath build --specpath build --distpath dist src\main.py
if ($LASTEXITCODE -ne 0) { throw "Build gagal." }

$hash = (Get-FileHash "dist\PdfCAD.exe" -Algorithm SHA256).Hash.ToLower()
Set-Content -Path "dist\PdfCAD.exe.sha256" -Value "$hash  PdfCAD.exe" -Encoding ascii
Write-Host "Selesai: dist\PdfCAD.exe ($((Get-Item dist\PdfCAD.exe).Length) byte)"
