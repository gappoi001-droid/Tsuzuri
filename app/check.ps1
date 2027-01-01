# Starts a published exe with --check on a desktop of its own, so nothing appears on the screen and no real data is used.
# check.ps1 <exe> <folder>   A copy of a library in <folder>\data is used when there is one.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
if (Test-Path "$Folder\result.txt") { throw "Already used: $Folder" }
$Exe = (Resolve-Path $Exe).Path; $Folder = (New-Item -ItemType Directory -Force $Folder).FullName
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class Hidden {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct Startup { public int cb; public string r, desktop, title; public int x, y, w, h, cx, cy, fill, flags; public short show, cb2; public IntPtr r2, i, o, e; }
  [StructLayout(LayoutKind.Sequential)] struct Info { public IntPtr process, thread; public int pid, tid; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateDesktop(string n, string d, IntPtr m, int f, uint a, IntPtr s);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CreateProcess(string a, StringBuilder c, IntPtr p, IntPtr t, bool i, uint f, IntPtr e, string d, ref Startup s, out Info o);
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
  [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
  [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);
  public static int Run(string exe, string arguments, uint ms) {
    if (CreateDesktop("TsuzuriCheck", null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero) == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
    var s = new Startup(); s.cb = Marshal.SizeOf(typeof(Startup)); s.desktop = "TsuzuriCheck"; Info o;
    if (!CreateProcess(exe, new StringBuilder("\"" + exe + "\" " + arguments), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref s, out o)) throw new System.ComponentModel.Win32Exception();
    if (WaitForSingleObject(o.process, ms) != 0) { TerminateProcess(o.process, -1); return -1; }
    int code; GetExitCodeProcess(o.process, out code); return code;
  }
}
'@
$code = [Hidden]::Run($Exe, '--check "' + $Folder + '"', 30000)
"exit $code"
if (Test-Path "$Folder\result.txt") { Get-Content "$Folder\result.txt" -Encoding UTF8 } else { 'no result' }
exit $code
