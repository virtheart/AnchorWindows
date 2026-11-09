$root = 'C:\WINDOWS\system32\config\systemprofile\.nuget\packages'
$patterns = @('ICompositionSupportsSystemBackdrop', 'SystemBackdropElement', 'CompositionGeometricClip', 'CreatePathGeometry')
Get-ChildItem $root -Directory | Where-Object { $_.Name -like 'microsoft.windowsappsdk*' } | ForEach-Object {
    Get-ChildItem $_.FullName -Recurse -Filter '*.winmd' | ForEach-Object {
        $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
        $text = [System.Text.Encoding]::UTF8.GetString($bytes)
        $strings = [regex]::Matches($text, '[\x20-\x7E]{5,}') | ForEach-Object { $_.Value }
        foreach ($p in $patterns) {
            $hits = $strings | Where-Object { $_ -match [regex]::Escape($p) } | Sort-Object -Unique
            if ($hits) {
                Write-Output ("== " + $_.FullName.Replace($root, '') + "  [" + $p + "]")
                $hits | ForEach-Object { Write-Output ("  " + $_) }
            }
        }
        # find namespace candidates near the interface name in raw string order
        $idx = [array]::IndexOf($strings, 'ICompositionSupportsSystemBackdrop')
        if ($idx -ge 0) {
            $lo = [Math]::Max(0, $idx - 6); $hi = [Math]::Min($strings.Count - 1, $idx + 6)
            Write-Output ("-- context around ICompositionSupportsSystemBackdrop in " + $_.Name)
            $strings[$lo..$hi] | ForEach-Object { Write-Output ("    " + $_) }
        }
    }
}