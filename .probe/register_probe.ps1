$ErrorActionPreference = 'Stop'
$log = 'C:\Temp\anchor_probe_reg.log'
$name = '6f3e9a2c-8b1d-4e5f-9a7c-2d4b6e8f0a1c'
try {
  Get-AppxPackage -Name $name | Remove-AppxPackage -ErrorAction SilentlyContinue
  Add-AppxPackage -Register 'C:\Build\AnchorProbe\AppxManifest.xml'
  $pkg = Get-AppxPackage -Name $name
  "OK PFN=$($pkg.PackageFamilyName)" | Out-File $log -Encoding utf8
  Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
} catch {
  "ERR $($_.Exception.Message)" | Out-File $log -Encoding utf8
}