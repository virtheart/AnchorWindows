$root = 'C:\WINDOWS\system32\config\systemprofile\.nuget\packages'
Get-ChildItem $root -Directory | Where-Object { $_.Name -like 'microsoft.windowsappsdk*' } | ForEach-Object {
    Get-ChildItem $_.FullName -Recurse -Filter '*.winmd' | ForEach-Object {
        $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
        $text = [System.Text.Encoding]::UTF8.GetString($bytes)
        $hits = [regex]::Matches($text, '[\x20-\x7E]{6,}') | ForEach-Object { $_.Value } |
            Where-Object { $_ -match 'Transparen' } | Sort-Object -Unique
        if ($hits) {
            Write-Output ("== " + $_.FullName.Replace($root, ''))
            $hits | ForEach-Object { Write-Output ("  " + $_) }
        }
    }
}