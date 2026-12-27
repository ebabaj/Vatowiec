#Requires -Version 5.1
# Okno wskazanego procesu o podanym tytule. Celowo bez AutomationElement.RootElement z zakresem Descendants: takie szukanie
# odpytuje okna wszystkich otwartych programow (2026-12-27 zbieglo sie z awaria Excela uzytkownika) i konczy sie bledem na cudzym oknie.
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class OwnProcessWindows {
 private delegate bool EnumProc(IntPtr hwnd, IntPtr data);
 [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr data);
 [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
 [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int size);
 [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
 public static bool Activate(int processId, IntPtr window) {
  SetForegroundWindow(window);
  uint owner; GetWindowThreadProcessId(GetForegroundWindow(), out owner);
  return owner == (uint)processId;
 }
 public static IntPtr Find(int processId, string title) {
  IntPtr found = IntPtr.Zero;
  EnumWindows(delegate(IntPtr hwnd, IntPtr data) {
   uint owner; GetWindowThreadProcessId(hwnd, out owner);
   if (owner != (uint)processId || !IsWindowVisible(hwnd)) return true;
   StringBuilder text = new StringBuilder(256); GetWindowText(hwnd, text, text.Capacity);
   if (text.ToString() != title) return true;
   found = hwnd; return false;
  }, IntPtr.Zero);
  return found;
 }
}
'@
function Close-OwnWindow($process, [string]$title) {
    $handle = [OwnProcessWindows]::Find($process.Id, $title)
    if ($handle -eq [IntPtr]::Zero) { return }
    # Okno moglo zniknac samo miedzy odszukaniem a zamknieciem.
    try {[System.Windows.Automation.AutomationElement]::FromHandle($handle).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()}
    catch [System.Windows.Automation.ElementNotAvailableException] { }
}
# Klawisze ida do okna na wierzchu: bez potwierdzenia, ze to okno tego procesu, proba nic nie wpisuje (inaczej tekst trafilby
# do programu uzytkownika).
function Send-OwnKeys($process, $element, [string[]]$keys) {
    $deadline = (Get-Date).AddSeconds(15)
    while (-not [OwnProcessWindows]::Activate($process.Id, $process.MainWindowHandle)) {
        if ((Get-Date) -gt $deadline) { throw 'Okno VATowca nie jest na wierzchu; proba nie wpisuje tekstu do innego programu.' }
        Start-Sleep -Milliseconds 200
    }
    $element.SetFocus()
    foreach ($key in $keys) {
        if (-not [OwnProcessWindows]::Activate($process.Id, $process.MainWindowHandle)) { throw 'Okno VATowca przestalo byc na wierzchu; przerwano wpisywanie.' }
        [System.Windows.Forms.SendKeys]::SendWait($key)
    }
}
