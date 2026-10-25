param([string]$Installer=(Join-Path (Split-Path -Parent $PSScriptRoot) '..\release\SFA安全认证补丁.exe'),[string]$ValidRoot)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class StartupDialogProbe {
 public delegate bool Visitor(IntPtr window,IntPtr context);
 [DllImport("user32.dll")] public static extern bool EnumWindows(Visitor visitor,IntPtr context);
 [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent,Visitor visitor,IntPtr context);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr window,StringBuilder text,int length);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
 public static IntPtr Find(int process) {
  IntPtr found=IntPtr.Zero;
  EnumWindows(delegate(IntPtr w,IntPtr c) {uint pid;GetWindowThreadProcessId(w,out pid);if(pid==process){found=w;return false;}return true;},IntPtr.Zero);
  return found;
 }
 public static string Text(IntPtr window) {
  StringBuilder result=new StringBuilder();
  EnumChildWindows(window,delegate(IntPtr w,IntPtr c){StringBuilder text=new StringBuilder(2048);GetWindowText(w,text,2048);result.AppendLine(text.ToString());return true;},IntPtr.Zero);
  return result.ToString();
 }
}
"@
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('SFA-Startup-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
if(!$ValidRoot) {
 $ValidRoot=Join-Path $fixture 'valid-root'
 $bin=Join-Path $ValidRoot 'TesterGUI\bin\Release';[void][IO.Directory]::CreateDirectory($bin)
 [IO.File]::WriteAllText((Join-Path $bin 'ISTAGUI.exe'),'offline GUI sentinel')
 [IO.File]::WriteAllText((Join-Path $bin 'ISTAGUI.exe.config'),'<configuration><appSettings/></configuration>')
}
foreach($case in @('wrong-directory','missing-gui')) {
 $root=Join-Path $fixture $case;[void][IO.Directory]::CreateDirectory($root)
 if($case -eq 'missing-gui'){[void][IO.Directory]::CreateDirectory((Join-Path $root 'TesterGUI\bin\Release'))}
 $exe=Join-Path $root 'SFA安全认证补丁.exe';Copy-Item -LiteralPath $Installer -Destination $exe
 $process=Start-Process -FilePath $exe -PassThru -WindowStyle Hidden
 try {
  $timer=[Diagnostics.Stopwatch]::StartNew();$window=[IntPtr]::Zero;$text=''
  while($timer.Elapsed.TotalSeconds -lt 10 -and -not $process.HasExited){
   $window=[StartupDialogProbe]::Find($process.Id)
   if($window -ne [IntPtr]::Zero){$text=[StartupDialogProbe]::Text($window);if($text -match 'ISTA' -and $text -match 'TesterGUI'){break}}
   Start-Sleep -Milliseconds 50
  }
  if($window -eq [IntPtr]::Zero){throw ($case+': no startup dialog')}
  if($text -notmatch 'ISTA' -or $text -notmatch 'TesterGUI'){throw ($case+': missing actionable path message: '+$text)}
  if($process.HasExited){throw ($case+': exited before user dismissed the dialog')}
  'PASS '+$case+' shows an actionable dialog and waits for dismissal'
  [void][StartupDialogProbe]::PostMessage($window,0x10,[IntPtr]::Zero,[IntPtr]::Zero)
  if(-not $process.WaitForExit(5000) -or $process.ExitCode -ne 0){throw ($case+': dialog dismissal failed')}
  'PASS '+$case+' exits normally after dismissal'
 } finally {if(-not $process.HasExited){$process.Kill();$process.WaitForExit()};$process.Dispose()}
}
$assembly=[Reflection.Assembly]::LoadFile([IO.Path]::GetFullPath($Installer))
$type=$assembly.GetType('Bridge.SfaPatch.InstallerWindow',$true)
$window=[Activator]::CreateInstance($type,[Reflection.BindingFlags]'Instance,NonPublic',$null,[object[]]@($ValidRoot),$null)
try {if($window.Text -ne 'SFA安全认证补丁'){throw 'Valid-root window mismatch'};'PASS valid ISTA root constructs the installer window'}finally{$window.Dispose()}
'Passed 5 focused startup checks.'
