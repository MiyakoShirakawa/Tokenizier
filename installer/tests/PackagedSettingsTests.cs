using System;
using System.IO;
using System.Linq;
using System.Reflection;

internal static class PackagedSettingsTests
{
    private static int count;
    private static void Check(bool value,string message) {if(!value) throw new Exception(message);count++;Console.WriteLine("PASS "+message);}
    private static int Main(string[] args)
    {
        try {
            bool vendorLoaded=false;
            AppDomain.CurrentDomain.AssemblyLoad+=delegate(object sender,AssemblyLoadEventArgs e) {
                string name=e.LoadedAssembly.GetName().Name;
                if(name.StartsWith("Rheingold",StringComparison.Ordinal) || name=="ISTAGUI") vendorLoaded=true;
            };
            string root=Path.GetDirectoryName(args[0]),bin=Path.Combine(root,@"TesterGUI\bin\Release");
            Assembly package=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            Type coordinator=package.GetType("Bridge.SfaPatch.InstallationUpdate",true);
            var execute=coordinator.GetMethod("Execute",BindingFlags.Static|BindingFlags.NonPublic,null,new[]{typeof(string),typeof(string)},null);
            object result=execute.Invoke(null,new object[]{root,"Inspect"});
            Check((bool)result.GetType().GetProperty("ok").GetValue(result,null),"fresh single EXE coordinator inspection succeeds without a sidecar parser");
            Check(!Directory.GetDirectories(bin).Any(path=>Path.GetFileName(path).StartsWith(".Bridge-Sfa",StringComparison.Ordinal)),"first coordinator inspection creates no update or settings backup");
            Type storeType=package.GetType("Bridge.SfaPatch.SfaSettings+WindowsStore",true);
            using(var store=(IDisposable)Activator.CreateInstance(storeType,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{root},null)) {
                object rules=storeType.GetMethod("ReadRules").Invoke(store,null);
                int[] locations=(int[])rules.GetType().GetProperty("RegistryLocations",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(rules,null);
                int[] expected=(args.Length>1 && args[1]=="protected")?new[]{0,1,2}:new[]{1,2};
                Check(locations.SequenceEqual(expected),"single EXE discovers native rule order");
                Check(package.GetType("dnlib.DotNet.ModuleDefMD",true).Assembly==package,"metadata parser is linked into the application");
                Check(!package.GetReferencedAssemblies().Any(a=>a.Name=="dnlib") && !AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name=="dnlib"),"no external parser reference or assembly is loaded");
                Check(package.GetManifestResourceNames().Contains("Bridge.SfaPatch.dnlib.LICENSE.txt"),"parser license included in package");
                bool denied=false;
                try {using(var writer=File.Open(Path.Combine(bin,"RheingoldCoreFramework.dll"),FileMode.Open,FileAccess.Write,FileShare.ReadWrite)) { }} catch(IOException) {denied=true;}
                Check(denied,"packaged reader locks its native inputs against mutation");
                Check(Directory.GetDirectories(bin,".Bridge-SfaSettings-*").Length==0,"metadata inspection creates no backup or settings files");
            }
            Check(!vendorLoaded,"no vendor assembly was loaded into CLR");
            Console.WriteLine("PASS "+count+" packaged assertions");return 0;
        } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}
