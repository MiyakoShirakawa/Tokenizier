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

    private static string ResolveInputsRoot()
    {
        string envInputs = Environment.GetEnvironmentVariable("ISTA_INPUTS_DIR");
        if (!String.IsNullOrWhiteSpace(envInputs) && Directory.Exists(envInputs)) return envInputs;
        string localInputs = Path.Combine(stageDir, "inputs");
        if (Directory.Exists(localInputs)) return localInputs;
        return localInputs;
    }

    private static string PrepareFixture(string name, bool copyDeps)
    {
        string dir = Path.Combine(rootDir, name);
        string bin = Path.Combine(dir, "bin");
        string output = Path.Combine(dir, "out");
        Directory.CreateDirectory(bin);
        string inputsRoot = ResolveInputsRoot();

        File.Copy(Path.Combine(inputsRoot, @"originals\RheingoldVehicleCommunication.dll"), Path.Combine(bin, "RheingoldVehicleCommunication.dll"), true);
        File.Copy(Path.Combine(inputsRoot, @"originals\RheingoldProgramming.dll"), Path.Combine(bin, "RheingoldProgramming.dll"), true);
        File.Copy(Path.Combine(inputsRoot, @"RheingoldSessionController.dll"), Path.Combine(bin, "RheingoldSessionController.dll"), true);
        File.Copy(Path.Combine(inputsRoot, @"originals\RheingoldFASTA.dll"), Path.Combine(bin, "RheingoldFASTA.dll"), true);

        foreach (string dll in Directory.GetFiles(istaBin, "*.dll")) {
            string leaf = Path.GetFileName(dll);
            if (leaf.Equals("RheingoldVehicleCommunication.dll", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("RheingoldProgramming.dll", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("RheingoldSessionController.dll", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("RheingoldFASTA.dll", StringComparison.OrdinalIgnoreCase) ||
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

        {
            string v1 = PrepareFixture("mv-v1", true);
            string bin = Path.Combine(v1, "bin"), outDir = Path.Combine(v1, "out"), rep = Path.Combine(v1, "report.json");
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V1 baseline NativePatchTool succeeds");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && r.modules.Length == 14 && r.modules.All(m => m.status == "Applied") && r.modifiedMethods.Length == 49, "V1 baseline applies all 14 modules (49 methods)");
            VerifyClrJit(outDir, bin, rep, 49, "V1 baseline");
        }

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
                var sc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic").Methods.Single(m => m.Name == "CalculateAndSignNcd" && m.Parameters.Count == 1);
                sc.Body.GetILProcessor().InsertBefore(sc.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var ev = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ECUValidationService").Methods.Single(m => m.Name == "RetrieveCertificatesFromServer" && m.Parameters.Count == 1);
                ev.Body.GetILProcessor().InsertBefore(ev.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var fm = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.FscImportManager").Methods.Single(m => m.Name == "CheckFscImportState");
                fm.Body.GetILProcessor().InsertBefore(fm.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var fscSingle = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.FscImportService").Methods.Single(m => m.Name == "GetFscCodeByAppNoFromAll");
                fscSingle.Body.GetILProcessor().InsertBefore(fscSingle.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var kds = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.KDS.ComponentTheftProtectionInteraction").Methods.Single(m => m.Name == "ShowWindowAndRunKdsOffline");
                kds.Body.GetILProcessor().InsertBefore(kds.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var hdd = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.Hdd.HddFscHandler").Methods.Single(m => m.Name == "DownloadFsc");
                hdd.Body.GetILProcessor().InsertBefore(hdd.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var voDl = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.VehicleOrderImportManager").Methods.Single(m => m.Name == "DownloadVo");
                voDl.Body.GetILProcessor().InsertBefore(voDl.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var zgwSvk = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ZgwRepairService").Methods.Single(m => m.Name == "GetSvkFromWebservice");
                zgwSvk.Body.GetILProcessor().InsertBefore(zgwSvk.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var zgwGate = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.ProgrammingErrorHandler").Methods.Single(m => m.Name == "HandleZgwRepair");
                zgwGate.Body.GetILProcessor().InsertBefore(zgwGate.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
                var bau = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ConnectionManager").Methods.Single(m => m.Name == "GetBauIStufe");
                bau.Body.GetILProcessor().InsertBefore(bau.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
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
            RewriteModule(Path.Combine(bin, "RheingoldFASTA.dll"), mod => {
                foreach (var r in mod.AssemblyReferences.Where(x => x.Name == "RheingoldCoreFramework")) r.Version = new Version(4, 70, 1, 0);
                var mac = mod.Types.Single(t => t.FullName == "BMW.Rheingold.FASTA.Fasta2ServiceNop").Methods.Single(m => m.Name == "get_MacAddressForRequests");
                mac.Body.GetILProcessor().InsertBefore(mac.Body.Instructions[0], Instruction.Create(OpCodes.Nop));
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V2 future 4.6x+ with shifted IL and bumped CoreFramework succeeds");
            var repObj = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(repObj.ok && repObj.modules.Length == 14 && repObj.modules.All(m => m.status == "Applied") && repObj.modifiedMethods.Length == 49, "V2 future adapts all 14 modules (49 methods)");
            VerifyClrJit(outDir, bin, rep, 49, "V2 future");
        }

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
                ModStatus(r, "SecureCoding") == "Applied" && ModStatus(r, "EcuValidation") == "Applied" &&
                ModStatus(r, "FscImport") == "Applied" && ModStatus(r, "KdsOffline") == "Applied" && ModStatus(r, "HddNavFsc") == "Applied" &&
                ModStatus(r, "VehicleOrderOffline") == "Applied" && ModStatus(r, "ZgwOfflineRescue") == "Applied" &&
                ModStatus(r, "FastaOfflineGuard") == "Applied" &&
                r.modifiedMethods.Length == 45, "V3 simulated 4.5x marks Protection/AOS NotPresent and patches 45 methods");
            VerifyClrJit(outDir, bin, rep, 45, "V3 4.5x");
        }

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
            RewriteModule(Path.Combine(bin, "RheingoldFASTA.dll"), mod => {
                var nop = mod.Types.Single(t => t.FullName == "BMW.Rheingold.FASTA.Fasta2ServiceNop");
                var mac = nop.Methods.Single(m => m.Name == "get_MacAddressForRequests");
                mac.Body.Instructions.Clear();
                mac.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ldstr, ""));
                mac.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret));
                foreach (var vm in nop.Methods.Where(m => m.Name == "UpdateProtocolTypeItemToPerformed" || m.Name == "ProtocolOnlinePatch")) {
                    vm.Body.Instructions.Clear();
                    vm.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret));
                }
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V4 simulated 4.4x NativePatchTool succeeds without Sec4Diag/BouncyCastle");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && ModStatus(r, "Sec4DiagDiagnostic") == "NotPresent" && ModStatus(r, "ProgrammingProtection") == "NotPresent" &&
                ModStatus(r, "Sec4DiagPsdzAos") == "NotPresent" && ModStatus(r, "FastaOfflineGuard") == "NotPresent" &&
                ModStatus(r, "SecureTokenAuto") == "Applied" && ModStatus(r, "SecureTokenManual") == "Applied" && ModStatus(r, "SfaPackage") == "Applied" &&
                ModStatus(r, "SecureCoding") == "Applied" && ModStatus(r, "EcuValidation") == "Applied" &&
                ModStatus(r, "FscImport") == "Applied" && ModStatus(r, "KdsOffline") == "Applied" && ModStatus(r, "HddNavFsc") == "Applied" &&
                ModStatus(r, "VehicleOrderOffline") == "Applied" && ModStatus(r, "ZgwOfflineRescue") == "Applied" &&
                r.modifiedMethods.Length == 35 && r.patchedAssemblies.Length == 1 && r.patchedAssemblies[0] == "RheingoldProgramming.dll",
                "V4 simulated 4.4x patches only RheingoldProgramming.dll (35 methods) with optional online check skipped");
            VerifyClrJit(outDir, bin, rep, 35, "V4 4.4x");
        }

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

        {
            string v7 = PrepareFixture("mv-v7", true);
            string bin = Path.Combine(v7, "bin"), outDir = Path.Combine(v7, "out"), rep = Path.Combine(v7, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var sc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic");
                foreach (var m in sc.Methods.Where(x => x.Name == "CalculateAndSignNcd").ToArray()) m.Name = "Removed_" + m.Name;
                var evs = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ECUValidationService");
                foreach (var m in evs.Methods.Where(x => x.Name == "CheckECUValidationServer" || x.Name == "RetrieveCertificatesFromServer").ToArray()) m.Name = "Removed_" + m.Name;
                var fsc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.FscImportService");
                foreach (var m in fsc.Methods.Where(x => x.Name == "DownloadRepFsc" || x.Name == "DownloadNewFsc").ToArray()) m.Name = "Removed_" + m.Name;
                var kds = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.KDS.ComponentTheftProtectionInteraction");
                foreach (var m in kds.Methods.Where(x => x.Name == "ShowWindowAndRunKdsOffline" || x.Name == "ShowWindowAndRunNewAndImprovedKdsOffline").ToArray()) m.Name = "Removed_" + m.Name;
                var hdd = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.Hdd.HddFscHandler");
                foreach (var m in hdd.Methods.Where(x => x.Name == "DownloadFsc" || x.Name == "GetNavigationMapsForExistingFSCs" || x.Name == "GetNavigationFCSs").ToArray()) m.Name = "Removed_" + m.Name;
                var vo = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.VehicleOrderImportManager");
                foreach (var m in vo.Methods.Where(x => x.Name == "DownloadVo").ToArray()) m.Name = "Removed_" + m.Name;
                var zgw = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ZgwRepairService");
                foreach (var m in zgw.Methods.Where(x => x.Name == "GetSvkFromWebservice" || x.Name == "GetEcuListFromWebService").ToArray()) m.Name = "Removed_" + m.Name;
                var peh = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.ProgrammingErrorHandler");
                foreach (var m in peh.Methods.Where(x => x.Name == "HandleZgwRepair").ToArray()) m.Name = "Removed_" + m.Name;
            });
            RewriteModule(Path.Combine(bin, "RheingoldFASTA.dll"), mod => {
                var nop = mod.Types.Single(t => t.FullName == "BMW.Rheingold.FASTA.Fasta2ServiceNop");
                var mac = nop.Methods.Single(m => m.Name == "get_MacAddressForRequests");
                mac.Body.Instructions.Clear();
                mac.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ldstr, ""));
                mac.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret));
                foreach (var vm in nop.Methods.Where(m => m.Name == "UpdateProtocolTypeItemToPerformed" || m.Name == "ProtocolOnlinePatch")) {
                    vm.Body.Instructions.Clear();
                    vm.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret));
                }
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V7 simulated build without Phase 1+2+3 modules succeeds");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && ModStatus(r, "SecureCoding") == "NotPresent" && ModStatus(r, "EcuValidation") == "NotPresent" &&
                ModStatus(r, "FscImport") == "NotPresent" && ModStatus(r, "KdsOffline") == "NotPresent" && ModStatus(r, "HddNavFsc") == "NotPresent" &&
                ModStatus(r, "VehicleOrderOffline") == "NotPresent" && ModStatus(r, "ZgwOfflineRescue") == "NotPresent" &&
                ModStatus(r, "FastaOfflineGuard") == "NotPresent" &&
                r.modifiedMethods.Length == 21,
                "V7 reports Phase 1+2+3 modules NotPresent and patches original 21 methods");
            VerifyClrJit(outDir, bin, rep, 21, "V7 legacy");
        }

        {
            string v8 = PrepareFixture("mv-v8", true);
            string bin = Path.Combine(v8, "bin"), outDir = Path.Combine(v8, "out"), rep = Path.Combine(v8, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var calc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic")
                    .Methods.Single(m => m.Name == "CalculateAndSignNcd" && m.Parameters.Count == 1);
                var call = calc.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "TryCalculateNcdAtUrl");
                ((MethodReference)call.Operand).Name = "MissingCalcNcd";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V8 broken SecureCoding fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "SecureCoding") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V8 reports SecureCoding=Unsupported and writes zero files");
        }

        {
            string v9 = PrepareFixture("mv-v9", true);
            string bin = Path.Combine(v9, "bin"), outDir = Path.Combine(v9, "out"), rep = Path.Combine(v9, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var ret = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ECUValidationService")
                    .Methods.Single(m => m.Name == "RetrieveCertificatesFromServer" && m.Parameters.Count == 1);
                var call = ret.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "PostJsonRequestToServer");
                ((MethodReference)call.Operand).Name = "MissingPostJson";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V9 broken EcuValidation fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "EcuValidation") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V9 reports EcuValidation=Unsupported and writes zero files");
        }

        {
            string v10 = PrepareFixture("mv-v10", true);
            string bin = Path.Combine(v10, "bin"), outDir = Path.Combine(v10, "out"), rep = Path.Combine(v10, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var st = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.FscImportManager")
                    .Methods.Single(m => m.Name == "CheckFscImportState");
                var call = st.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ShowImportNewItemsPage");
                ((MethodReference)call.Operand).Name = "MissingShowNewItems";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V10 broken FscImport fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "FscImport") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V10 reports FscImport=Unsupported and writes zero files");
        }

        {
            string v9b = PrepareFixture("mv-v9b", true);
            string bin = Path.Combine(v9b, "bin"), outDir = Path.Combine(v9b, "out"), rep = Path.Combine(v9b, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var ipb = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ProgrammingService")
                    .Methods.Single(m => m.Name == "ExecuteIPBEcuValidation");
                var call = ipb.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ExecuteEcuValidationViaBusinessServiceProgrammes");
                ipb.Body.GetILProcessor().InsertAfter(call, Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Nop));
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V9b corrupted ExecuteIPBEcuValidation fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "EcuValidation") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V9b reports EcuValidation=Unsupported and writes zero files");
        }

        {
            string v11 = PrepareFixture("mv-v11", true);
            string bin = Path.Combine(v11, "bin"), outDir = Path.Combine(v11, "out"), rep = Path.Combine(v11, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var fsc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.FscImportService");
                foreach (var m in fsc.Methods.Where(x => x.Name == "GetFscCodeByAppNoFromAll" || x.Name == "RefreshRefurbishFscCodesInCache").ToArray()) m.Name = "Removed_" + m.Name;
                var retActual = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ProgrammingEngine.States.RetrieveActualSwtEnablingCodesState");
                foreach (var m in retActual.Methods.Where(x => x.Name == "Handle").ToArray()) m.Name = "Removed_" + m.Name;
                var kds = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.KDS.ComponentTheftProtectionInteraction");
                foreach (var m in kds.Methods.Where(x => x.Name == "ShowWindowAndRunKdsOffline" || x.Name == "ShowWindowAndRunNewAndImprovedKdsOffline").ToArray()) m.Name = "Removed_" + m.Name;
                var hdd = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.Hdd.HddFscHandler");
                foreach (var m in hdd.Methods.Where(x => x.Name == "DownloadFsc" || x.Name == "GetNavigationMapsForExistingFSCs" || x.Name == "GetNavigationFCSs").ToArray()) m.Name = "Removed_" + m.Name;
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V11 absent Phase 2 methods skips cleanly");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && ModStatus(r, "FscImport") == "Applied" && ModStatus(r, "KdsOffline") == "NotPresent" && ModStatus(r, "HddNavFsc") == "NotPresent" &&
                ModStatus(r, "VehicleOrderOffline") == "Applied" && ModStatus(r, "ZgwOfflineRescue") == "Applied" && ModStatus(r, "FastaOfflineGuard") == "Applied" && r.modifiedMethods.Length == 41,
                "V11 marks KdsOffline/HddNavFsc NotPresent and skips optional FscImport extensions (41 methods)");
            VerifyClrJit(outDir, bin, rep, 41, "V11 no-phase2");
        }

        {
            string v12 = PrepareFixture("mv-v12", true);
            string bin = Path.Combine(v12, "bin"), outDir = Path.Combine(v12, "out"), rep = Path.Combine(v12, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var kds = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.KDS.ComponentTheftProtectionInteraction")
                    .Methods.Single(m => m.Name == "ShowWindowAndRunKdsOffline");
                var call = kds.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ComponentTheftProtectionOfflineProcessor");
                ((MethodReference)call.Operand).Name = "MissingKdsProc";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V12 broken KdsOffline fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "KdsOffline") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V12 reports KdsOffline=Unsupported and writes zero files");
        }

        {
            string v13 = PrepareFixture("mv-v13", true);
            string bin = Path.Combine(v13, "bin"), outDir = Path.Combine(v13, "out"), rep = Path.Combine(v13, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var dl = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.Hdd.HddFscHandler")
                    .Methods.Single(m => m.Name == "DownloadFsc");
                var call = dl.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "GetFSCList");
                ((MethodReference)call.Operand).Name = "MissingGetFscList";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V13 broken HddNavFsc fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "HddNavFsc") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V13 reports HddNavFsc=Unsupported and writes zero files");
        }

        {
            string v14 = PrepareFixture("mv-v14", true);
            string bin = Path.Combine(v14, "bin"), outDir = Path.Combine(v14, "out"), rep = Path.Combine(v14, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var single = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.FscImportService")
                    .Methods.Single(m => m.Name == "GetFscCodeByAppNoFromAll");
                var call = single.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "EvaluateFscCode");
                ((MethodReference)call.Operand).Name = "MissingEvaluateFscCode";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V14 broken GetFscCodeByAppNoFromAll fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "FscImport") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V14 reports FscImport=Unsupported and writes zero files");
        }

        {
            string v10b = PrepareFixture("mv-v10b", true);
            string bin = Path.Combine(v10b, "bin"), outDir = Path.Combine(v10b, "out"), rep = Path.Combine(v10b, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var huShow = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.ActivateHeadUnitManager")
                    .Methods.Single(m => m.Name == "ShowPageAfterStart" && m.Parameters.Count == 0);
                huShow.Parameters.Add(new ParameterDefinition(mod.TypeSystem.Boolean));
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V10b ActivateHeadUnitManager.ShowPageAfterStart signature drift fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "FscImport") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V10b reports FscImport=Unsupported and writes zero files");
        }

        {
            string v10c = PrepareFixture("mv-v10c", true);
            string bin = Path.Combine(v10c, "bin"), outDir = Path.Combine(v10c, "out"), rep = Path.Combine(v10c, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var huRef = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.ActivateHeadUnitManager")
                    .Methods.Single(m => m.Name == "RefreshRefurbishFscCache" && m.Parameters.Count == 2);
                huRef.Parameters.Add(new ParameterDefinition(mod.TypeSystem.Boolean));
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V10c ActivateHeadUnitManager.RefreshRefurbishFscCache signature drift fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "FscImport") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V10c reports FscImport=Unsupported and writes zero files");
        }

        {
            string v9c = PrepareFixture("mv-v9c", true);
            string bin = Path.Combine(v9c, "bin"), outDir = Path.Combine(v9c, "out"), rep = Path.Combine(v9c, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var ipb = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ProgrammingService")
                    .Methods.Single(m => m.Name == "ExecuteIPBEcuValidation");
                var call = ipb.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ExecuteEcuValidationViaBusinessServiceProgrammes");
                ((MethodReference)call.Operand).Name = "MovedBspFallback";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V9c ExecuteIPBEcuValidation missing BSP fallback while calling ECUValidationService fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "EcuValidation") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V9c reports EcuValidation=Unsupported and writes zero files");
        }

        {
            string v8b = PrepareFixture("mv-v8b", true);
            string bin = Path.Combine(v8b, "bin"), outDir = Path.Combine(v8b, "out"), rep = Path.Combine(v8b, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var calc = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic")
                    .Methods.Single(m => m.Name == "CalculateAndSignNcd" && m.Parameters.Count == 1);
                calc.Parameters.Add(new ParameterDefinition(mod.TypeSystem.Boolean));
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V8b CalculateAndSignNcd signature drift fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "SecureCoding") == "Unsupported" && (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V8b reports SecureCoding=Unsupported and writes zero files");
        }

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

        {
            string v15 = PrepareFixture("mv-v15", true);
            string bin = Path.Combine(v15, "bin"), outDir = Path.Combine(v15, "out"), rep = Path.Combine(v15, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var vo = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.VehicleOrderImportManager")
                    .Methods.Single(m => m.Name == "DownloadVo" && m.Parameters.Count == 0);
                var call = vo.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "GetServiceStateLayer2Update");
                ((MethodReference)call.Operand).Name = "MissingSsl2VoFetch";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V15 broken DownloadVo fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "VehicleOrderOffline") == "Unsupported" &&
                (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V15 reports VehicleOrderOffline=Unsupported and writes zero files");
        }

        {
            string v16 = PrepareFixture("mv-v16", true);
            string bin = Path.Combine(v16, "bin"), outDir = Path.Combine(v16, "out"), rep = Path.Combine(v16, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var svk = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Common.ZgwRepairService")
                    .Methods.Single(m => m.Name == "GetSvkFromWebservice" && m.Parameters.Count == 1);
                var call = svk.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "GetServiceStateLayer2Update");
                ((MethodReference)call.Operand).Name = "MissingSsl2ZgwFetch";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V16 broken ZgwRepairService.GetSvkFromWebservice fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "ZgwOfflineRescue") == "Unsupported" &&
                (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V16 reports ZgwOfflineRescue=Unsupported and writes zero files");
        }

        {
            string v17 = PrepareFixture("mv-v17", true);
            string bin = Path.Combine(v17, "bin"), outDir = Path.Combine(v17, "out"), rep = Path.Combine(v17, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var hz = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.Controller.ProgrammingErrorHandler")
                    .Methods.Single(m => m.Name == "HandleZgwRepair" && m.Parameters.Count == 0);
                var cfg = hz.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "getConfigStringAsBoolean");
                ((MethodReference)cfg.Operand).Name = "MissingOnlineModeCfg";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V17 broken HandleZgwRepair online gate fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "ZgwOfflineRescue") == "Unsupported" &&
                (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V17 reports ZgwOfflineRescue=Unsupported and writes zero files");
        }

        {
            string v18 = PrepareFixture("mv-v18", true);
            string bin = Path.Combine(v18, "bin"), outDir = Path.Combine(v18, "out"), rep = Path.Combine(v18, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldProgramming.dll"), mod => {
                var bau = mod.Types.Single(t => t.FullName == "BMW.Rheingold.Programming.ConnectionManager")
                    .Methods.Single(m => m.Name == "GetBauIStufe" && m.Parameters.Count == 0);
                var cfg = bau.Body.Instructions.First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "getConfigString");
                ((MethodReference)cfg.Operand).Name = "MissingBuildILevelCfg";
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V18 broken ConnectionManager.GetBauIStufe anchor fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "ZgwOfflineRescue") == "Unsupported" &&
                (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V18 reports ZgwOfflineRescue=Unsupported and writes zero files");
        }

        {
            string v19 = PrepareFixture("mv-v19", true);
            string bin = Path.Combine(v19, "bin"), outDir = Path.Combine(v19, "out"), rep = Path.Combine(v19, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldFASTA.dll"), mod => {
                var nop = mod.Types.Single(t => t.FullName == "BMW.Rheingold.FASTA.Fasta2ServiceNop");
                var mac = nop.Methods.Single(m => m.Name == "get_MacAddressForRequests");
                mac.Body.Instructions.Clear();
                mac.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ldstr, "000000000000"));
                mac.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret));
                foreach (var vm in nop.Methods.Where(m => m.Name == "UpdateProtocolTypeItemToPerformed" || m.Name == "ProtocolOnlinePatch")) {
                    vm.Body.Instructions.Clear();
                    vm.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret));
                }
            });
            Check(RunNativePatchTool(bin, outDir, rep) == 0, "V19 vendor-fixed Fasta2ServiceNop degrades FastaOfflineGuard to NotPresent");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(r.ok && ModStatus(r, "FastaOfflineGuard") == "NotPresent" && r.modifiedMethods.Length == 46 &&
                !r.patchedAssemblies.Contains("RheingoldFASTA.dll"),
                "V19 marks FastaOfflineGuard=NotPresent and does not emit RheingoldFASTA.dll (46 methods)");
            VerifyClrJit(outDir, bin, rep, 46, "V19 fasta-fixed");
        }

        {
            string v20 = PrepareFixture("mv-v20", true);
            string bin = Path.Combine(v20, "bin"), outDir = Path.Combine(v20, "out"), rep = Path.Combine(v20, "report.json");
            RewriteModule(Path.Combine(bin, "RheingoldFASTA.dll"), mod => {
                var mac = mod.Types.Single(t => t.FullName == "BMW.Rheingold.FASTA.Fasta2ServiceNop")
                    .Methods.Single(m => m.Name == "get_MacAddressForRequests");
                mac.ReturnType = mod.TypeSystem.Int32;
            });
            Check(RunNativePatchTool(bin, outDir, rep) != 0, "V20 Fasta2ServiceNop.get_MacAddressForRequests signature drift fails closed");
            var r = new JavaScriptSerializer().Deserialize<VariantReport>(File.ReadAllText(rep));
            Check(!r.ok && ModStatus(r, "FastaOfflineGuard") == "Unsupported" &&
                (!Directory.Exists(outDir) || Directory.GetFiles(outDir, "Rheingold*.dll").Length == 0),
                "V20 reports FastaOfflineGuard=Unsupported and writes zero files");
        }

        Console.WriteLine("Passed " + count + " multi-version compatibility checks.");
        return count;
    }
}
