# Authenticode-sign one file with the PFX supplied through environment variables.
# Used by the CI workflow, but can also be run locally on a Windows machine:
#
#   $env:WINDOWS_SIGNING_PFX_BASE64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))
#   $env:WINDOWS_SIGNING_PFX_PASSWORD = "..."
#   ./sign.ps1 -Path "artifacts/x64/AnchorWindows.exe"
#
# Requires a Windows SDK installation (signtool.exe). An RFC3161 timestamp is
# always added, so the signature stays valid after the certificate expires.

param(
    [Parameter(Mandatory = $true)][string]$Path
)

$ErrorActionPreference = 'Stop'

$b64  = $env:WINDOWS_SIGNING_PFX_BASE64
$pass = $env:WINDOWS_SIGNING_PFX_PASSWORD
if (-not $b64 -or -not $pass) {
    throw 'WINDOWS_SIGNING_PFX_BASE64 and WINDOWS_SIGNING_PFX_PASSWORD must be set'
}

$pfx = Join-Path $env:TEMP 'anchor-codesign.pfx'
[IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($b64))

try {
    $signtool = Get-ChildItem `
        'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe',
        'C:\Program Files\Windows Kits\10\bin\*\x64\signtool.exe' `
        -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending |
        Select-Object -First 1
    if (-not $signtool) {
        throw 'signtool.exe not found - install the Windows SDK'
    }

    $target = (Resolve-Path $Path).Path
    & $signtool.FullName sign /f $pfx /p $pass `
        /fd SHA256 /td SHA256 `
        /tr 'http://timestamp.acs.microsoft.com' `
        /d 'Anchor for Windows' $target
    if ($LASTEXITCODE -ne 0) {
        throw "signtool sign failed with exit code $LASTEXITCODE"
    }

    & $signtool.FullName verify /pa $target
    if ($LASTEXITCODE -ne 0) {
        throw 'signature verification failed'
    }
    Write-Host "Signed: $target"
}
finally {
    Remove-Item $pfx -Force -ErrorAction SilentlyContinue
}
