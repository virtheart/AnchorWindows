$root = 'C:\WINDOWS\system32\config\systemprofile\.nuget\packages'
Get-ChildItem $root -Directory | Where-Object { $_.Name -like 'microsoft.windowsappsdk*' } | ForEach-Object {
    Get-ChildItem $_.FullName -Recurse -Filter '*.winmd' | ForEach-Object {
        $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
        $text = [System.Text.Encoding]::UTF8.GetString($bytes)
        $hits = [regex]::Matches($text, '[\x20-\x7E]{6,}') | ForEach-Object { $_.Value } |
            Where-Object { $_ -match 'HostBackdrop|GeometricClip|PathGeometry|CreateColorBrush|DropShadow' } | Sort-Object -Unique
        if ($hits) {
            Write-Output ("== " + $_.Name + "  [" + $_.Directory.Parent.Parent.Parent.Name + "]")
            $hits | Select-Object -First 12 | ForEach-Object { Write-Output ("  " + $_) }
        }
    }
}
Write-Output "== Windowing winmd location =="
Get-ChildItem $root -Recurse -Filter 'Microsoft.UI.Windowing.winmd' | Select-Object -ExpandProperty FullName