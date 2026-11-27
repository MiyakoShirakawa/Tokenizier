param([string]$Installer=(Join-Path (Split-Path -Parent $PSScriptRoot) '..\release\ISTA离线工作台.exe'),[string]$ValidRoot='E:\ISTA')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class StartupDialogProbe {
 [StructLayout(LayoutKind.Sequential)]
 public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
 public delegate bool Visitor(IntPtr window,IntPtr context);
 [DllImport("user32.dll")] public static extern bool EnumWindows(Visitor visitor,IntPtr context);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr window,StringBuilder text,int length);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window,out RECT rect);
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
 $exe=Join-Path $nonIsta 'ISTA离线工作台.exe'
 Copy-Item -LiteralPath $Installer -Destination $exe
 $process=Start-Process -FilePath $exe -PassThru
 try {
  $timer=[Diagnostics.Stopwatch]::StartNew();$window=[IntPtr]::Zero
  while($timer.Elapsed.TotalSeconds -lt 12 -and -not $process.HasExited){$window=[StartupDialogProbe]::Find($process.Id);if($window -ne [IntPtr]::Zero){break};Start-Sleep -Milliseconds 50}
  if($window -eq [IntPtr]::Zero){throw 'non-ista launch: InstallerWindow did not appear'}
  $title=[StartupDialogProbe]::Title($window)
  if($title -notmatch 'ISTA'){throw ('non-ista launch unexpected window title: '+$title)}
  if([StartupDialogProbe]::IsIconic($window)){throw 'non-ista launch started minimized'}
  $rect=New-Object StartupDialogProbe+RECT
  if(-not [StartupDialogProbe]::GetWindowRect($window,[ref]$rect)){throw 'GetWindowRect failed'}
  $w=$rect.Right-$rect.Left;$h=$rect.Bottom-$rect.Top
  if($w -lt 600 -or $h -lt 560){throw ('unexpected window dimensions: '+$w+'x'+$h)}
  $winRect=New-Object System.Drawing.Rectangle($rect.Left,$rect.Top,$w,$h)
  $insideAny=$false
  foreach($scr in [System.Windows.Forms.Screen]::AllScreens){
   $wa=$scr.WorkingArea
   if($winRect.Left -ge $wa.Left -and $winRect.Top -ge $wa.Top -and $winRect.Right -le $wa.Right -and $winRect.Bottom -le $wa.Bottom){$insideAny=$true;break}
  }
  if(-not $insideAny){throw ('window bounds outside monitor working area: '+$winRect.ToString())}
  'PASS anywhere launch opens visible on-screen InstallerWindow cleanly'

  $second=Start-Process -FilePath $exe -PassThru
  try {
   if(-not $second.WaitForExit(8000)){throw 'second instance did not exit cleanly'}
   if($second.ExitCode -ne 0){throw ('second instance exit code: '+$second.ExitCode)}
   if($process.HasExited -or -not [StartupDialogProbe]::IsWindowVisible($window) -or [StartupDialogProbe]::IsIconic($window)){
    throw 'primary instance lost visibility after second launch'
   }
   'PASS second instance signals primary window and exits with code 0'
  } finally {if(-not $second.HasExited){$second.Kill();$second.WaitForExit()};$second.Dispose()}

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
  $busyProp=$type.GetProperty('Busy',[Reflection.BindingFlags]'Instance,Public,NonPublic')
  if($null -ne $busyProp -and [bool]$busyProp.GetValue($window,$null)){Start-Sleep -Milliseconds 800}
  $window.Dispose()
 }
 'Passed 6 focused startup checks.'
} finally {
 Remove-Item -LiteralPath $fixture -Recurse -Force -ErrorAction SilentlyContinue
}
