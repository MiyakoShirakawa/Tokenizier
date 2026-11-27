param([string]$Installer=(Join-Path (Split-Path -Parent $PSScriptRoot) '..\release\SFA安全认证补丁.exe'),[string]$ValidRoot='E:\ISTA')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class StartupDialogProbe {
 public delegate bool Visitor(IntPtr window,IntPtr context);
 [DllImport("user32.dll")] public static extern bool EnumWindows(Visitor visitor,IntPtr context);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr window,StringBuilder text,int length);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
 public static IntPtr Find(int process) {
  IntPtr found=IntPtr.Zero;
  EnumWindows(delegate(IntPtr w,IntPtr c) {
   uint pid;GetWindowThreadProcessId(w,out pid);
   if(pid==process && IsWindowVisible(w) && (Title(w).Contains("ISTA") || Title(w).Contains("SFA"))){found=w;return false;}
   return true;
  },IntPtr.Zero);
  return found;
 }
 public static string Title(IntPtr window) {
  StringBuilder text=new StringBuilder(512);
  GetWindowText(window,text,512);
  return text.ToString();
 }
}
"@
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('SFA-Startup-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
try {
 $nonIsta=Join-Path $fixture 'non-ista'
 [void][IO.Directory]::CreateDirectory($nonIsta)
 $exe=Join-Path $nonIsta 'SFA安全认证补丁.exe'
 Copy-Item -LiteralPath $Installer -Destination $exe
 $process=Start-Process -FilePath $exe -PassThru
 try {
  $timer=[Diagnostics.Stopwatch]::StartNew();$window=[IntPtr]::Zero
  while($timer.Elapsed.TotalSeconds -lt 12 -and -not $process.HasExited){$window=[StartupDialogProbe]::Find($process.Id);if($window -ne [IntPtr]::Zero){break};Start-Sleep -Milliseconds 50}
  if($window -eq [IntPtr]::Zero){throw 'non-ista launch: InstallerWindow did not appear'}
  $title=[StartupDialogProbe]::Title($window)
  if($title -notmatch 'ISTA'){throw ('non-ista launch unexpected window title: '+$title)}
  if($process.HasExited){throw 'non-ista launch exited prematurely'}
  'PASS anywhere launch opens InstallerWindow cleanly from non-ISTA directory'
  $closeDeadline=[Diagnostics.Stopwatch]::StartNew()
  while($closeDeadline.Elapsed.TotalSeconds -lt 15 -and -not $process.HasExited){
   [void][StartupDialogProbe]::PostMessage($window,0x0010,[IntPtr]::Zero,[IntPtr]::Zero)
   if($process.WaitForExit(400)){break}
  }
  if(-not $process.HasExited -or $process.ExitCode -ne 0){throw ('window close failed: exited='+$process.HasExited+' code='+$process.ExitCode)}
  'PASS anywhere launch exits cleanly on window close'
 } finally {if(-not $process.HasExited){$process.Kill();$process.WaitForExit()};$process.Dispose()}

 $assembly=[Reflection.Assembly]::LoadFile([IO.Path]::GetFullPath($Installer))
 $det=$assembly.GetType('Bridge.SfaPatch.IstaPathDetector',$true)
 $validRes=$det.GetMethod('ValidateRoot',[Reflection.BindingFlags]'Static,Public,NonPublic').Invoke($null,[object[]]@([string]$ValidRoot))
 if($validRes -ne $ValidRoot){throw 'IstaPathDetector.ValidateRoot rejected valid ISTA root'}
 'PASS IstaPathDetector accepts valid ISTA root'
 $badRes=$det.GetMethod('ValidateRoot',[Reflection.BindingFlags]'Static,Public,NonPublic').Invoke($null,[object[]]@([string]$fixture))
 if($null -ne $badRes){throw 'IstaPathDetector accepted non-ISTA directory'}
 'PASS IstaPathDetector rejects non-ISTA directory'

 $type=$assembly.GetType('Bridge.SfaPatch.InstallerWindow',$true)
 $window=[Activator]::CreateInstance($type,[Reflection.BindingFlags]'Instance,NonPublic',$null,[object[]]@([string]$ValidRoot),$null)
 try {
  if($window.Text -notmatch 'ISTA'){throw 'Valid-root window mismatch: '+$window.Text}
  'PASS valid ISTA root constructs InstallerWindow'
 } finally {
  if($window.Busy){Start-Sleep -Milliseconds 800}
  $window.Dispose()
 }
 'Passed 5 focused startup checks.'
} finally {
 Remove-Item -LiteralPath $fixture -Recurse -Force -ErrorAction SilentlyContinue
}
