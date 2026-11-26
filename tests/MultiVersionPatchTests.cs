using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class MultiVersionPatchTests
{
    private static int count;
    private static string stageDir;
    private static string rootDir;
    private static string istaBin = @"E:\ISTA\TesterGUI\bin\Release";

    private static void Check(bool cond, string label)
    {
        if (!cond) throw new Exception("MultiVersion failure: " + label);
        count++;
        Console.WriteLine("PASS " + label);
    }

    private sealed class VariantReport
    {
        public bool ok { get; set; }
        public string error { get; set; }
        public ModInfo[] modules { get; set; }
        public string[] patchedAssemblies { get; set; }
        public object[] modifiedMethods { get; set; }
    }

    private sealed class ModInfo
    {
        public string id { get; set; }
        public string status { get; set; }
        public string reason { get; set; }
        public string[] methods { get; set; }
    }

    private static DefaultAssemblyResolver MakeResolver(string dir)
    {
        var r = new DefaultAssemblyResolver();
        r.AddSearchDirectory(dir);
        r.AddSearchDirectory(RuntimeEnvironment.GetRuntimeDirectory());
        return r;
    }

    private static void RewriteModule(string path, Action<ModuleDefinition> edit)
    {
        string tmp = path + ".tmp";
        using (var mod = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true, AssemblyResolver = MakeResolver(Path.GetDirectoryName(path)) })) {
            edit(mod);
            mod.Write(tmp);
        }
        File.Delete(path);
        File.Move(tmp, path);
    }

    private static string PrepareFixture(string name, bool copyDeps)
    {
        string dir = Path.Combine(rootDir, name);
        string bin = Path.Combine(dir, "bin");
        string output = Path.Combine(dir, "out");
        Directory.CreateDirectory(bin);

        File.Copy(Path.Combine(stageDir, @"inputs\originals\RheingoldVehicleCommunication.dll"), Path.Combine(bin, "RheingoldVehicleCommunication.dll"), true);
        File.Copy(Path.Combine(stageDir, @"inputs\originals\RheingoldProgramming.dll"), Path.Combine(bin, "RheingoldProgramming.dll"), true);
        File.Copy(Path.Combine(stageDir, @"inputs\RheingoldSessionController.dll"), Path.Combine(bin, "RheingoldSessionController.dll"), true);

        foreach (string dll in Directory.GetFiles(istaBin, "*.dll")) {
            string leaf = Path.GetFileName(dll);
            if (leaf.Equals("RheingoldVehicleCommunication.dll", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("RheingoldProgramming.dll", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("RheingoldSessionController.dll", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("Bridge.IstaManualAuth.dll", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("QRCoder.dll", StringComparison.OrdinalIgnoreCase)) continue;
            if (!copyDeps && leaf.StartsWith("Microsoft.Web.WebView2", StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(dll, Path.Combine(bin, leaf), true);
        }
        File.Copy(Path.Combine(istaBin, "ISTAGUI.exe"), Path.Combine(bin, "ISTAGUI.exe"), true);
        return dir;
    }

    private static int RunNativePatchTool(string bin, string output, string reportPath)
    {
        string tool = Path.Combine(stageDir, @"installer\obj\NativePatchTool.exe");
        string template = Path.Combine(stageDir, @"dist\Bridge.IstaManualAuth.dll");
        var psi = new ProcessStartInfo {
            FileName = tool,
            Arguments = "\"" + bin + "\" \"" + output + "\" \"" + template + "\" \"" + reportPath + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using (var p = Process.Start(psi)) {
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    private static void VerifyClrJit(string outBin, string depBin, string reportPath, int expectedMethods, string label)
    {
        var psi = new ProcessStartInfo {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
            Arguments = "-NoLogo -NoProfile -NonInteractive -File \"" + Path.Combine(stageDir, @"tests\Test-ClrLoad.ps1") +
                "\" -Bin \"" + outBin + "\" -DependencyBin \"" + depBin + "\" -MethodManifest \"" + reportPath + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.EnvironmentVariables["PSModulePath"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\Modules");
        using (var p = Process.Start(psi)) {
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception(label + " CLR probe failed: " + stderr + "\n" + stdout);
            var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(stdout);
            Check((bool)parsed["helperSignatureVerified"], label + " helper strong-name verified");
            var resolved = (System.Collections.ICollection)parsed["integrationMethodsResolved"];
            Check(resolved.Count == expectedMethods, label + " CLR JIT verified all " + expectedMethods + " methods");
        }
    }

    private static string ModStatus(VariantReport r, string id)
    {
        return r.modules.Single(m => m.id == id).status;
    }

    internal static int Run(string stage, string root)
    {
        count = 0;
        stageDir = stage;
        rootDir = root;

        // V1: Baseline 4.60.30.33676 -> 6/6 Applied, 21 methods
        {
            string v1 = PrepareFixture("mv-v1", true);
            string bin = Path.Combine(v1, "bin"), outDir = Path.Combine(v1, "out"), rep = Path.Combine(v1, "report.json");
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V1 baseline NativePatchTool succeeds");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && r.modules.All(m => m.status == "Applied") && r.modifiedMethods.Length == 21, "V1 baseline applies all 6 modules (21 methods)");
            VerifyClrJit(outDir, bin, rep, 21, "V1 baseline");
        }

        // V2: Future 4.6x+ (extra Nop + locals inside methods, bumped version on CoreFramework & ISTAGUI) -> 6/6 Applied, 21 methods
        {
            string v2 = PrepareFixture("mv-v2", true);
            string bin = Path.Combine(v2, "bin"), outDir = Path.Combine(v2, "out"), rep = Path.Combine(v2, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldCoreFramework.dll"), mod => mod.Assembly.Name.Version = new Version(4, 70, 1, 0));
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                foreach (var r in mod.AssemblyReferences.Where(x => x.Name == "RheingoldCoreFramework")) r.Version = new Version(4, 70, 1, 0);
                var tg = mod.Types.SelectMany(t => t.NestedTypes.Concat(new[] { t })).Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeTokenGenerator");
                var ret = tg.Methods.Single(m => m.Name == "RetrieveSfaResponseFromServer" && m.Parameters.Count == 3);
                ret.Body.Variables.Add(new VariableDefinition(mod.TypeSystem.Int32));
                var il = ret.Body.GetILProcessor();
                il.InsertBefore(ret.Body.Instructions[0], il.Create(OpCodes.Nop));
                il.InsertBefore(ret.Body.Instructions[0], il.Create(OpCodes.Nop));
                var sfa = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.SfaService").Methods.Single(m => m.Name == "TryRetrieveSecureTokensFromServer");
                sfa.Body.GetILProcessor().InsertBefore(sfa.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
            });
            RewriteModule(Path.Combine(bin, "RheingoldVehicleCommunication.dll"), mod => {
                foreach (var r in mod.AssemblyReferences.Where(x => x.Name == "RheingoldCoreFramework")) r.Version = new Version(4, 70, 1, 0);
                var ecu = mod.Types.Single(t => t.FullName == "BMW.Rheingold.VehicleCommunication.ECUKom");
                var req = ecu.Methods.Single(m => m.Name == "RequestCertificate");
                var backend = req.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "SendDataToBackend");
                req.Body.GetILProcessor().InsertBefore(backend, Instruction.Create(OpCodes.Nop));
            });
            RewriteModule(Path.Combine(bin, "RheingoldSessionController.dll"), mod => {
                foreach (var r in mod.AssemblyReferences.Where(x => x.Name == "RheingoldCoreFramework")) r.Version = new Version(4, 70, 1, 0);
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V2 future 4.6x+ with shifted IL and bumped CoreFramework succeeds");
            var repObj = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(repObj.ok && repObj.modules.All(m => m.status == "Applied") && repObj.modifiedMethods.Length == 21, "V2 future adapts all 6 modules (21 methods)");
            VerifyClrJit(outDir, bin, rep, 21, "V2 future");
        }

        // V3: Simulated 4.5x (no ProgrammingProtection, no AOS PSdZ Sec4Diag, no WebView2 DLLs) -> 4 Applied, 2 NotPresent, 17 methods
        {
            string v3 = PrepareFixture("mv-v3", false);
            string bin = Path.Combine(v3, "bin"), outDir = Path.Combine(v3, "out"), rep = Path.Combine(v3, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldCoreContracts.dll"), mod => {
                var isvc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.CoreFramework.ISecureEcuModeService");
                foreach (var m in isvc.Methods.Where(x => x.Name == "GenerateProgrammingProtectionTokenRequestFile" || x.Name == "ImportProgrammingProtectionTokens").ToArray())
                    isvc.Methods.Remove(m);
            });
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var svc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.SecureEcuModeService");
                foreach (var m in svc.Methods.Where(x => x.Name == "GenerateProgrammingProtectionTokenRequestFile" || x.Name == "ImportProgrammingProtectionTokens" || x.Name == "PostEcuProgrammingProtectionTokenRequest").ToArray())
                    m.Name = "Removed_" + m.Name;
                var conn = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ConnectionManager");
                foreach (var m in conn.Methods.Where(x => x.Name == "RegisterCallbackAndPassCertificatesToPsdz").ToArray()) m.Name = "Removed_" + m.Name;
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V3 simulated 4.5x NativePatchTool succeeds cleanly");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && ModStatus(r, "ProgrammingProtection") == "NotPresent" && ModStatus(r, "Sec4DiagPsdzAos") == "NotPresent" &&
                ModStatus(r, "SecureTokenAuto") == "Applied" && ModStatus(r, "SecureTokenManual") == "Applied" &&
                ModStatus(r, "SfaPackage") == "Applied" && ModStatus(r, "Sec4DiagDiagnostic") == "Applied" &&
                r.modifiedMethods.Length == 17, "V3 simulated 4.5x marks Protection/AOS NotPresent and patches 17 methods");
            VerifyClrJit(outDir, bin, rep, 17, "V3 4.5x");
        }

        // V4: Simulated 4.4x (no Sec4Diag, no Protection, no AOS, no IsSecureFeatureActivationServerOnline, no BouncyCastle/WebView2) -> 3 Applied, 10 methods, only RheingoldProgramming.dll patched
        {
            string v4 = PrepareFixture("mv-v4", false);
            string bin = Path.Combine(v4, "bin"), outDir = Path.Combine(v4, "out"), rep = Path.Combine(v4, "report.json");
            File.Delete(Path.Combine(bin, "BouncyCastle.Cryptography.dll"));
            RewriteModule(Path.Combine(bin, "RheingoldVehicleCommunication.dll"), mod => {
                var ecu = mod.Types.Single(t => t.FullName == "BMW.Rheingold.VehicleCommunication.ECUKom");
                foreach (var m in ecu.Methods.Where(x => x.Name == "RequestCaAndSubCACertificates" || x.Name == "RequestCertificate" || x.Name == "HandleS29Authentication" || x.Name == "CheckAuthentificationState").ToArray())
                    m.Name = "Removed_" + m.Name;
            });
            RewriteModule(Path.Combine(bin, "RheingoldCoreContracts.dll"), mod => {
                var isvc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.CoreFramework.ISecureEcuModeService");
                foreach (var m in isvc.Methods.Where(x => x.Name == "GenerateProgrammingProtectionTokenRequestFile" || x.Name == "ImportProgrammingProtectionTokens").ToArray())
                    isvc.Methods.Remove(m);
            });
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var svc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.SecureEcuModeService");
                foreach (var m in svc.Methods.Where(x => x.Name == "GenerateProgrammingProtectionTokenRequestFile" || x.Name == "ImportProgrammingProtectionTokens" || x.Name == "PostEcuProgrammingProtectionTokenRequest").ToArray())
                    m.Name = "Removed_" + m.Name;
                var conn = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ConnectionManager");
                foreach (var m in conn.Methods.Where(x => x.Name == "RegisterCallbackAndPassCertificatesToPsdz").ToArray()) m.Name = "Removed_" + m.Name;
                var sfa = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.SfaService");
                foreach (var m in sfa.Methods.Where(x => x.Name == "IsSecureFeatureActivationServerOnline").ToArray()) m.Name = "Removed_" + m.Name;
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V4 simulated 4.4x NativePatchTool succeeds without Sec4Diag/BouncyCastle");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && ModStatus(r, "Sec4DiagDiagnostic") == "NotPresent" && ModStatus(r, "ProgrammingProtection") == "NotPresent" &&
                ModStatus(r, "Sec4DiagPsdzAos") == "NotPresent" &&
                ModStatus(r, "SecureTokenAuto") == "Applied" && ModStatus(r, "SecureTokenManual") == "Applied" && ModStatus(r, "SfaPackage") == "Applied" &&
                r.modifiedMethods.Length == 10 && r.patchedAssemblies.Length == 1 && r.patchedAssemblies[0] == "RheingoldProgramming.dll",
                "V4 simulated 4.4x patches only RheingoldProgramming.dll (10 methods) with optional online check skipped");
            VerifyClrJit(outDir, bin, rep, 10, "V4 4.4x");
        }

        // V5: Negative fail-closed - ECUKom.RequestCertificate missing SendDataToBackend -> Sec4DiagDiagnostic Unsupported, exit != 0, 0 files written
        {
            string v5 = PrepareFixture("mv-v5", true);
            string bin = Path.Combine(v5, "bin"), outDir = Path.Combine(v5, "out"), rep = Path.Combine(v5, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldVehicleCommunication.dll"), mod => {
                var req = mod.Types.Single(t => t.FullName == "BMW.Rheingold.VehicleCommunication.ECUKom").Methods.Single(m => m.Name == "RequestCertificate");
                var backend = req.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "SendDataToBackend");
                ((MethodReference)backend.Operand).Name = "MissingBackendSend";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V5 broken RequestCertificate fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "Sec4DiagDiagnostic") == "Unsupported" &&
                (r.patchedAssemblies == null || r.patchedAssemblies.Length == 0) &&
                (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V5 reports Sec4DiagDiagnostic=Unsupported and writes zero patched native DLLs");
        }

        // V6: Negative fail-closed - RetrieveSfaResponseFromServer missing PostJsonRequestToServer -> SecureTokenAuto Unsupported, exit != 0
        {
            string v6 = PrepareFixture("mv-v6", true);
            string bin = Path.Combine(v6, "bin"), outDir = Path.Combine(v6, "out"), rep = Path.Combine(v6, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var ret = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeTokenGenerator")
                    .Methods.Single(m => m.Name == "RetrieveSfaResponseFromServer" && m.Parameters.Count == 3);
                var post = ret.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "PostJsonRequestToServer");
                ((MethodReference)post.Operand).Name = "MissingPostJson";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V6 broken RetrieveSfaResponseFromServer fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "SecureTokenAuto") == "Unsupported" &&
                (r.patchedAssemblies == null || r.patchedAssemblies.Length == 0) &&
                (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V6 reports SecureTokenAuto=Unsupported and writes zero patched native DLLs");
        }

        // V6b: Negative fail-closed - RegisterCallbackAndPassCertificatesToPsdz keeps SendDataToBackend but loses BuildRequestModelForPSdZInAos -> Sec4DiagPsdzAos Unsupported
        {
            string v6b = PrepareFixture("mv-v6b", true);
            string bin = Path.Combine(v6b, "bin"), outDir = Path.Combine(v6b, "out"), rep = Path.Combine(v6b, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var reg = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ConnectionManager")
                    .Methods.Single(m => m.Name == "RegisterCallbackAndPassCertificatesToPsdz");
                var build = reg.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "BuildRequestModelForPSdZInAos");
                ((MethodReference)build.Operand).Name = "MovedBuildRequestModel";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V6b Sec4DiagPsdzAos missing BuildRequestModel while SendDataToBackend remains fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "Sec4DiagPsdzAos") == "Unsupported" &&
                (r.patchedAssemblies == null || r.patchedAssemblies.Length == 0),
                "V6b reports Sec4DiagPsdzAos=Unsupported and writes zero files");
        }

        // V5b: Negative fail-closed - request methods removed while CheckAuthentificationState retains Sec4Diag references -> Sec4DiagDiagnostic Unsupported
        {
            string v5b = PrepareFixture("mv-v5b", true);
            string bin = Path.Combine(v5b, "bin"), outDir = Path.Combine(v5b, "out"), rep = Path.Combine(v5b, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldVehicleCommunication.dll"), mod => {
                var ecu = mod.Types.Single(t => t.FullName == "BMW.Rheingold.VehicleCommunication.ECUKom");
                foreach (var m in ecu.Methods.Where(x => x.Name == "RequestCaAndSubCACertificates" || x.Name == "RequestCertificate" || x.Name == "HandleS29Authentication").ToArray())
                    m.Name = "Removed_" + m.Name;
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V5b partial Sec4Diag with CheckAuthentificationState remaining fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "Sec4DiagDiagnostic") == "Unsupported" &&
                (r.patchedAssemblies == null || r.patchedAssemblies.Length == 0),
                "V5b reports Sec4DiagDiagnostic=Unsupported and writes zero files");
        }

        // V5c: Negative fail-closed - RheingoldVehicleCommunication.dll missing while RheingoldSessionController Logic::HandleVCIDevice calls InitVCI -> Sec4DiagDiagnostic Unsupported
        {
            string v5c = PrepareFixture("mv-v5c", true);
            string bin = Path.Combine(v5c, "bin"), outDir = Path.Combine(v5c, "out"), rep = Path.Combine(v5c, "report.json");
            File.Delete(Path.Combine(bin, "RheingoldVehicleCommunication.dll"));
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V5c missing VehicleCommunication with Logic::HandleVCIDevice->InitVCI fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "Sec4DiagDiagnostic") == "Unsupported" &&
                (r.patchedAssemblies == null || r.patchedAssemblies.Length == 0),
                "V5c reports Sec4DiagDiagnostic=Unsupported and writes zero files");
        }

        Console.WriteLine("Passed " + count + " multi-version compatibility checks.");
        return count;
    }
}
