# Rewrites Package.appxmanifest in-place for a Microsoft Store submission.
#
# Values come from Partner Center -> your app -> Product management ->
# "View app identity details". They must match EXACTLY (case, spaces, punctuation).
#
# Usage (CI sets these as environment variables / repository secrets):
#   $env:STORE_IDENTITY_NAME = '...'
#   $env:STORE_PUBLISHER = 'CN=...'
#   $env:STORE_PUBLISHER_DISPLAY_NAME = '...'
#   $env:STORE_PACKAGE_VERSION = '1.0.0.0'
#   ./store/apply-identity.ps1 -Manifest Package.appxmanifest
#
# Also drops the Windows.Universal target family (Win32 desktop apps should
# target Windows.Desktop only) and enforces version segment 4 == 0.

param(
    [string]$Manifest = 'Package.appxmanifest'
)

$ErrorActionPreference = 'Stop'

$name    = $env:STORE_IDENTITY_NAME
$pub     = $env:STORE_PUBLISHER
$pubName = $env:STORE_PUBLISHER_DISPLAY_NAME
$version = $env:STORE_PACKAGE_VERSION

if (-not (Test-Path $Manifest)) { throw "Manifest not found: $Manifest" }

$text = [IO.File]::ReadAllText($Manifest)
$original = $text
$configured = [bool]($name -and $pub -and $pubName)

if ($configured) {
    $text = $text.Replace('Name="5f1ece60-d04b-418a-97f9-58253cf09432"', "Name=`"$name`"")
    $text = $text.Replace('Publisher="CN=chenchun"', "Publisher=`"$pub`"")
    $text = $text.Replace('<PublisherDisplayName>chenchun</PublisherDisplayName>', "<PublisherDisplayName>$pubName</PublisherDisplayName>")
} else {
    Write-Host '::warning::STORE_IDENTITY_NAME / STORE_PUBLISHER / STORE_PUBLISHER_DISPLAY_NAME are not set. Keeping the local dev identity - this package CANNOT be submitted to the Store.'
}

$text = [regex]::Replace($text, '(?m)^\s*<TargetDeviceFamily Name="Windows\.Universal"[^>]*/>\s*\r?\n', '')

if ($version) {
    if ($version -notmatch '^\d+\.\d+\.\d+\.0$') {
        throw "Version must have 0 as its fourth segment (Store reserves it), got: $version"
    }
    $text = [regex]::Replace($text, 'Version="\d+\.\d+\.\d+\.\d+"', "Version=`"$version`"")
}

if ($configured -and $text -eq $original) {
    throw 'No substitutions applied - the manifest layout changed. Inspect Package.appxmanifest and update this script.'
}

[IO.File]::WriteAllText($Manifest, $text, [Text.UTF8Encoding]::new($true))

Write-Host '--- resulting identity ---'
Select-String -Path $Manifest -Pattern 'Name="|Publisher="|PublisherDisplayName|TargetDeviceFamily|Version="' |
    ForEach-Object { $_.Line.Trim() }
