$root = 'C:\WINDOWS\system32\config\systemprofile\.nuget\packages'
Get-ChildItem "$root\microsoft.windowsappsdk.interactiveexperiences" -Recurse -Filter 'Microsoft.UI.winmd' | Select-Object -First 1 | ForEach-Object {
    $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
    $text = [System.Text.Encoding]::UTF8.GetString($bytes)
    $strings = [regex]::Matches($text, '[\x20-\x7E]{5,}') | ForEach-Object { $_.Value }
    $hits = $strings | Where-Object { $_ -match 'GeometrySource2D|CompositionPath' } | Sort-Object -Unique
    $hits | ForEach-Object { Write-Output $_ }
}