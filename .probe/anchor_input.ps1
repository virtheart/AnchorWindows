param([int]$X = 0, [int]$Y = 0, [int]$Kind = 1)
$ErrorActionPreference = 'Continue'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Inp {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  public static void Click(int x, int y, int kind) {
    SetCursorPos(x, y);
    System.Threading.Thread.Sleep(150);
    uint down = kind == 2 ? 0x0008u : (kind == 4 ? 0x0020u : 0x0002u);
    uint up = kind == 2 ? 0x0010u : (kind == 4 ? 0x0040u : 0x0004u);
    mouse_event(down, 0, 0, 0, UIntPtr.Zero);
    System.Threading.Thread.Sleep(60);
    mouse_event(up, 0, 0, 0, UIntPtr.Zero);
  }
}
'@
if ($X -eq 0 -and $Y -eq 0) {
    $spec = Get-Content 'C:\Temp\click.txt' -ErrorAction SilentlyContinue
    if ($spec) { $parts = $spec -split ','; $X = [int]$parts[0]; $Y = [int]$parts[1]; if ($parts.Count -gt 2) { $Kind = [int]$parts[2] } }
}
$log = 'C:\Temp\anchor_input.log'
"click $X,$Y kind=$Kind" | Out-File $log -Encoding utf8
"screen={0}x{1}" -f [Inp]::GetSystemMetrics(0), [Inp]::GetSystemMetrics(1) | Add-Content $log
if ($X -ne 0 -or $Y -ne 0) {
    [Inp]::Click($X, $Y, $Kind)
}
'done' | Add-Content $log
