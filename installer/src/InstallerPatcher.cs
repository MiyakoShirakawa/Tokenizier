using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Mono.Cecil;

internal static class InstallerPatcher
{
    private static bool Framework(AssemblyNameReference reference)
    {
        return reference.Name == "mscorlib" || reference.Name == "System" ||
               reference.Name.StartsWith("System.", StringComparison.Ordinal) ||
               reference.Name == "WindowsBase" || reference.Name == "PresentationCore" ||
               reference.Name == "PresentationFramework";
    }

    private static int Main(string[] args)
    {
        try {
            if (args.Length < 3 || args.Length > 5)
                throw new ArgumentException("Usage: NativePatchTool <installed-bin> <output-directory> <helper-template> [report-json-out] [originals-dir]");
            string installed = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]), template = Path.GetFullPath(args[2]);
            string reportPath = args.Length >= 4 && !String.IsNullOrWhiteSpace(args[3]) ? Path.GetFullPath(args[3]) : null;
            string originals = args.Length >= 5 && !String.IsNullOrWhiteSpace(args[4]) ? Path.GetFullPath(args[4]) : installed;
            if (String.Equals(installed.TrimEnd(Path.DirectorySeparatorChar), output.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Patch output must be separate from the installation.");
            Directory.CreateDirectory(output);

            DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(installed);
            resolver.AddSearchDirectory(Path.GetDirectoryName(template));
            resolver.AddSearchDirectory(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
            ReaderParameters reader = new ReaderParameters { InMemory = true, ReadSymbols = false, AssemblyResolver = resolver };

            using (ModuleDefinition gui = ModuleDefinition.ReadModule(Path.Combine(installed, "ISTAGUI.exe"), reader)) {
                if (gui.Assembly == null) throw new InvalidDataException("Missing ISTA application metadata.");
            }

            string helper = Path.Combine(output, "Bridge.IstaManualAuth.dll");
            using (ModuleDefinition module = ModuleDefinition.ReadModule(template, reader)) {
                if (!module.Assembly.Name.HasPublicKey || (module.Attributes & ModuleAttributes.StrongNameSigned) == 0)
                    throw new InvalidDataException("Adapter template must have a strong-name identity.");
                AssemblyNameReference[] external = module.AssemblyReferences.Where(r => !Framework(r)).ToArray();
                if (external.Length != 1 || external[0].Name != "QRCoder")
                    throw new InvalidDataException("Adapter template has unexpected non-framework dependency.");
                using (ModuleDefinition qr = ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(template), "QRCoder.dll"), reader)) {
                    if (!external[0].PublicKeyToken.SequenceEqual(qr.Assembly.Name.PublicKeyToken))
                        throw new InvalidDataException("QRCoder identity differs.");
                }
                File.Copy(template, helper, false);
            }

            string sessionOrig = Path.Combine(originals, "RheingoldSessionController.dll");
            if (!File.Exists(sessionOrig)) sessionOrig = Path.Combine(installed, "RheingoldSessionController.dll");

            PatchTool.PatchExecutionReport report;
            int result = PatchTool.PatchInstalledFiles(
                new[] { originals, output, helper, installed, sessionOrig },
                out report);
            if (reportPath != null) {
                File.WriteAllText(reportPath, new JavaScriptSerializer().Serialize(report), new System.Text.UTF8Encoding(false));
            }
            if (result != 0) return result;
            File.Copy(Path.Combine(Path.GetDirectoryName(template), "QRCoder.dll"), Path.Combine(output, "QRCoder.dll"), false);
            return 0;
        }
        catch (Exception error) {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
