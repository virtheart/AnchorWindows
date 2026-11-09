$path = 'C:\WINDOWS\system32\config\systemprofile\.nuget\packages\microsoft.windowsappsdk.winui\2.6.5\metadata\Microsoft.UI.Xaml.winmd'
$bytes = [System.IO.File]::ReadAllBytes($path)
$text = [System.Text.Encoding]::UTF8.GetString($bytes)
[regex]::Matches($text, '[\x20-\x7E]{6,}') | ForEach-Object { $_.Value } |
    Where-Object { $_ -match 'Transparen|BackdropElement' } | Sort-Object -Unique