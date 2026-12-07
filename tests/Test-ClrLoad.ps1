param([string]$Bin='E:\ISTA\TesterGUI\bin\Release', [string]$DependencyBin='E:\ISTA\TesterGUI\bin\Release', [Parameter(Mandatory=$true)][string]$MethodManifest)
$ErrorActionPreference='Stop'
$loads=New-Object 'Collections.Generic.List[object]'
$resolver=[ResolveEventHandler]{
    param($sender,$eventArgs)
    $name=(New-Object Reflection.AssemblyName($eventArgs.Name)).Name
    foreach($directory in @($Bin,$DependencyBin)){
        $candidate=Join-Path $directory ($name+'.dll')
        if(Test-Path -LiteralPath $candidate){return [Reflection.Assembly]::LoadFrom($candidate)}
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
try {
    Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class SfaSignatureProbe { [DllImport("mscoree.dll", CharSet=CharSet.Unicode)] public static extern bool StrongNameSignatureVerificationEx(string path, bool force, out bool verified); }'
    $signatureVerified=$false
    if(-not [SfaSignatureProbe]::StrongNameSignatureVerificationEx((Join-Path $Bin 'Bridge.IstaManualAuth.dll'),$true,[ref]$signatureVerified) -or -not $signatureVerified){throw 'Adapter strong-name signature is invalid.'}
    $assemblies=@{}
    foreach($name in @('Bridge.IstaManualAuth.dll','QRCoder.dll','RheingoldVehicleCommunication.dll','RheingoldProgramming.dll','RheingoldSessionController.dll','RheingoldFASTA.dll')){
        $path=Join-Path $Bin $name
        if(-not (Test-Path -LiteralPath $path)){continue}
        $assembly=[Reflection.Assembly]::LoadFrom($path)
        $assemblies[$name]=$assembly
        $loads.Add([pscustomobject]@{file=$name;identity=$assembly.FullName;location=$assembly.Location;sha256=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()})
    }
    $helperTypes=$assemblies['Bridge.IstaManualAuth.dll'].GetTypes()
    $methods=New-Object 'Collections.Generic.List[object]'
    $flags=[Reflection.BindingFlags]'Instance,Static,Public,NonPublic,DeclaredOnly'
    $manifest=Get-Content -LiteralPath $MethodManifest -Raw | ConvertFrom-Json
    foreach($entry in $manifest.modifiedMethods){
        $signature=$entry.method
        $split=$signature.IndexOf('::')
        $typeName=$signature.Substring(0,$split).Split(' ')[-1]
        $open=$signature.IndexOf('(',$split)
        $methodName=$signature.Substring($split+2,$open-$split-2)
        $parameterText=$signature.Substring($open+1,$signature.Length-$open-2)
        $parameterCount=if($parameterText.Length -eq 0){0}else{$parameterText.Split(',').Length}
        $type=$assemblies[$entry.assembly].GetType($typeName,$true)
        $matching=@($type.GetMethods($flags) | Where-Object {$_.Name -ceq $methodName} | Where-Object {$_.GetParameters().Length -eq $parameterCount})
        if($matching.Count -ne 1){throw ('Ambiguous integration method: '+$signature)}
        $method=$matching[0]
        $body=$method.GetMethodBody()
        if($null -eq $body){throw ('Missing CIL method body: '+$signature)}
        try {[Runtime.CompilerServices.RuntimeHelpers]::PrepareMethod($method.MethodHandle)}
        catch {throw ('JIT preparation failed: '+$signature+'; '+$_.Exception.GetBaseException().Message)}
        $parameters=@($method.GetParameters() | ForEach-Object {$_.ParameterType.FullName})
        $methods.Add([pscustomobject]@{assembly=$entry.assembly;declaringType=$type.FullName;method=$method.Name;parameters=$parameters;returnType=$method.ReturnType.FullName;cilBytes=$body.GetILAsByteArray().Length;exceptionRegions=$body.ExceptionHandlingClauses.Count;jitPrepared=$true})
    }
    [ordered]@{runtime=[Environment]::Version.ToString();processBits=([IntPtr]::Size*8);helperSignatureVerified=$signatureVerified;loadedAssemblies=$loads;helperTypesResolved=$helperTypes.Count;integrationMethodsResolved=$methods;nativeBusinessMethodsExecuted=$false;istaUiProcess=$false;scope='Isolated CLR load, reflection, and JIT preparation. The probe does not call target constructors or business methods.'} | ConvertTo-Json -Depth 9
}finally{[AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)}
