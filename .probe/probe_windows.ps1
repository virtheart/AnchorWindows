$ErrorActionPreference = 'Continue'
$log = 'C:\Temp\probe_windows.log'
$lines = New-Object System.Collections.Generic.List[string]

Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class Probe
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern int GetClassName(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, ref RECT rect, uint winIni);

    public struct RECT { public int Left, Top, Right, Bottom; }

    public static string Dump(int pid)
    {
        var sb = new StringBuilder();
        EnumWindows((h, l) =>
        {
            uint owner;
            GetWindowThreadProcessId(h, out owner);
            if (owner != (uint)pid) return true;

            RECT r;
            GetWindowRect(h, out r);
            var cls = new StringBuilder(256);
            GetClassName(h, cls, 256);
            var title = new StringBuilder(256);
            GetWindowText(h, title, 256);

            sb.AppendFormat(
                "HWND={0} vis={1} rect={2},{3},{4},{5} size={6}x{7} dpi={8} class=[{9}] title=[{10}] style=0x{11:X} ex=0x{12:X}\n",
                h, IsWindowVisible(h) ? 1 : 0, r.Left, r.Top, r.Right, r.Bottom,
                r.Right - r.Left, r.Bottom - r.Top, GetDpiForWindow(h),
                cls, title, GetWindowLong(h, -16), GetWindowLong(h, -20));
            return true;
        }, IntPtr.Zero);
        return sb.ToString();
    }

    public static string WorkArea()
    {
        RECT r;
        SystemParametersInfo(0x0030, 0, ref r, 0);
        return string.Format("workarea={0},{1},{2},{3}", r.Left, r.Top, r.Right, r.Bottom);
    }
}
'@

$procs = Get-Process AnchorWindows -ErrorAction SilentlyContinue
if ($procs) {
    foreach ($p in $procs) {
        $lines.Add("PID=$($p.Id) Session=$($p.SessionId) Start=$($p.StartTime.ToString('HH:mm:ss')) Path=$($p.Path)")
        $lines.Add([Probe]::Dump($p.Id))
    }
} else {
    $lines.Add('NO PROCESS')
}

$lines.Add([Probe]::WorkArea())

$lines.Add('--- notify icon settings ---')
Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' -ErrorAction SilentlyContinue | ForEach-Object {
    $item = Get-ItemProperty $_.PSPath
    if ($item.ExecutablePath -like '*AnchorWindows*') {
        $lines.Add("$($_.PSChildName) ExecutablePath=$($item.ExecutablePath) IsPromoted=$($item.IsPromoted) IconSnapshot=$($item.IconSnapshot)")
    }
}

$lines.Add('--- recent app errors ---')
Get-WinEvent -FilterHashtable @{ LogName='Application'; StartTime=(Get-Date).AddMinutes(-20); Level=2 } -ErrorAction SilentlyContinue |
    Where-Object { $_.Message -like '*AnchorWindows*' } |
    Select-Object -First 6 |
    ForEach-Object {
        $lines.Add("[{0}] {1} id={2} {3}" -f $_.TimeCreated, $_.ProviderName, $_.Id, $_.LevelDisplayName)
        $lines.Add($_.Message)
        $lines.Add('')
    }

$lines.Add('--- wer reports ---')
Get-ChildItem "$env:LOCALAPPDATA\Microsoft\Windows\WER\ReportArchive" -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*AnchorWindows*' } |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 2 |
    ForEach-Object {
        $lines.Add($_.FullName)
        $wer = Join-Path $_.FullName 'Report.wer'
        if (Test-Path $wer) {
            Get-Content $wer -ErrorAction SilentlyContinue | Where-Object { $_ -match 'FriendlyEventName|Sig\[|AppName|Exception|Stack' } | Select-Object -First 20 | ForEach-Object { $lines.Add($_) }
        }
    }

$lines | Out-File $log -Encoding utf8
